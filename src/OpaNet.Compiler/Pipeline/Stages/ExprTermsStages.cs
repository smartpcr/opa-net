// -----------------------------------------------------------------------
// <copyright file="ExprTermsStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (rewriteExprTerms, rewriteExprTermsInHead,
// rewriteExprTermsInBody, appendToBody, expandExpr, expandExprTerm, expandExprRef, expandExprTermArray,
// rewriteWithModifiers, rewriteWithModifiersInBody, rewriteWithModifier, validateWith, validateWithBuiltinTarget,
// validateWithFunctionValue, isBuiltinRefOrVar, isInputRef, isDataRef, rewriteEquals, rewriteDynamicTerms,
// rewriteDynamics*, equalityFactory.Generate) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>RewriteExprTerms</c>, <c>RewriteWithValues</c>, <c>RewriteEquals</c> and <c>RewriteDynamicTerms</c>: the stages
/// that flatten nested calls, <c>with</c> values and dynamic operands into generated vars bound by earlier expressions.
/// </summary>
internal static class ExprTermsStages
{
    /// <summary><c>RewriteExprTerms</c>: nested calls become output-argument calls (<c>f(g(x))</c> to <c>g(x, __local0__); f(__local0__)</c>).</summary>
    public static ICompilerStage RewriteExprTerms { get; } = new CompilerStage(StageNames.RewriteExprTerms, context =>
    {
        var rw = new ExprTermsRewriter(context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules));
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            context.SetModule(name, ResolveRefsStage.CopyModule(module, [.. module.Rules.Select(rw.Rule)]));
        }
    });

    /// <summary><c>RewriteWithValues</c>: validates <c>with</c> targets and binds values that need evaluation to generated vars.</summary>
    public static ICompilerStage RewriteWithValues { get; } = new CompilerStage(StageNames.RewriteWithValues, context =>
    {
        var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            var found = false;
            new AstVisitor(x => found = found || x is With).Walk(module);
            if (!found)
            {
                continue;
            }

            var rw = new WithRewriter(gen, context.Capabilities.Catalog, context.RuleTree);
            var rules = module.Rules.Select(rw.Rule).ToList();
            context.Error([.. rw.Errors]);
            context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
        }
    });

    /// <summary><c>RewriteEquals</c>: <c>equal(a, b)</c> expressions become unifications <c>a = b</c>.</summary>
    public static ICompilerStage RewriteEquals { get; } = new CompilerStage(StageNames.RewriteEquals, context =>
    {
        var modified = false;
        foreach (var name in context.SortedNames)
        {
            var rw = new EqualsRewriter();
            var module = context.Modules[name];
            var rules = module.Rules.Select(rw.Rule).ToList();
            if (rw.Modified)
            {
                modified = true;
                context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
            }
        }

        if (modified)
        {
            context.RequiredBuiltins.Add("equal");
        }
    });

    /// <summary><c>RewriteDynamicTerms</c>: refs and comprehensions in operands are bound to generated vars first (eager evaluation).</summary>
    public static ICompilerStage RewriteDynamicTerms { get; } = new CompilerStage(StageNames.RewriteDynamicTerms, context =>
    {
        var dyn = new DynamicsRewriter(context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules));
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            context.SetModule(name, ResolveRefsStage.CopyModule(module, [.. module.Rules.Select(dyn.Rule)]));
        }
    });

    /// <summary>equalityFactory.Generate: <c>__localN__ = other</c>, located at <paramref name="other"/>.</summary>
    internal static Expr Generate(LocalVarGenerator gen, Term other) => Eq(AstCopy.VarTerm(gen.Generate(), other.Location), other, other.Location);

    internal static Expr Eq(Term lhs, Term rhs, Location? location, IReadOnlyList<With>? with = null) => new()
    {
        Terms = new CallTerms([AstCopy.OperatorTerm("eq", null), lhs, rhs]),
        Generated = true,
        With = with ?? [],
        Location = location,
    };

    // compile.go isEmptyBody.
    internal static bool IsEmptyBody(IReadOnlyList<Expr> body) =>
        body.Count == 0 || (body.Count == 1 && body[0].With.Count == 0 && !body[0].Negated && body[0].Terms is Term { Value: BooleanValue { Value: true } });

    // compile.go appendToBody: the first expression replaces an empty `true` body.
    internal static Body AppendToBody(Body body, IReadOnlyList<Expr> exprs)
    {
        if (exprs.Count == 0)
        {
            return body;
        }

        var list = body.Exprs.ToList();
        if (list.Count == 1 && IsEmptyBody(list))
        {
            list.Clear();
        }

        return AstCopy.Body([.. list, .. exprs]);
    }

    private static Expr WithModifiers(Expr e, IReadOnlyList<With> with) => with.Count == 0 ? e : AstCopy.Expr(e, with: with);

    /// <summary>compile.go expandExpr/expandExprTerm over rules and bodies.</summary>
    internal sealed class ExprTermsRewriter(LocalVarGenerator gen)
    {
        // rewriteExprTermsInHead then rewriteExprTermsInBody; WalkRules visits else clauses after their rule.
        public Rule Rule(Rule r)
        {
            var h = r.Head;
            var body = r.Body;
            var args = new List<Term>();
            foreach (var a in h.Args)
            {
                var (support, output) = this.Term(a);
                body = AppendToBody(body, support);
                args.Add(output);
            }

            Term? key = null, value = null;
            if (h.Key is not null)
            {
                (var support, key) = this.Term(h.Key);
                body = AppendToBody(body, support);
            }

            if (h.Value is not null)
            {
                (var support, value) = this.Term(h.Value);
                body = AppendToBody(body, support);
            }

            body = this.Body(body);
            var head = AstCopy.Head(h, args: args, key: key, value: value);
            return ResolveRefsStage.CopyRule(r, head, body, r.Else is null ? null : this.Rule(r.Else));
        }

        public Body Body(Body body) =>
            IsEmptyBody(body.Exprs) ? body : AstCopy.Body(body.Exprs.SelectMany(this.Expr).ToList());

        private List<Expr> Expr(Expr e)
        {
            var result = new List<Expr>();
            var with = new List<With>();
            foreach (var w in e.With)
            {
                var (extras, value) = this.Term(w.Value);
                with.Add(new With { Target = w.Target, Value = value, Location = w.Location });
                result.AddRange(extras);
            }

            switch (e.Terms)
            {
                case Term t:
                {
                    var (extras, term) = this.Term(t);
                    result.AddRange(extras.Select(x => WithModifiers(x, with)));
                    result.Add(AstCopy.Expr(e, term, with));
                    break;
                }

                case CallTerms ct:
                {
                    var terms = ct.Terms.ToList();
                    for (var i = 1; i < terms.Count; i++)
                    {
                        (var extras, terms[i]) = this.Term(terms[i]);
                        result.AddRange(extras.Select(x => WithModifiers(x, with)));
                    }

                    result.Add(AstCopy.Expr(e, new CallTerms(terms) { Location = ct.Location }, with));
                    break;
                }

                case Every ev:
                {
                    var local = AstCopy.VarTerm(gen.Generate(), ev.Domain.Location);
                    var extras = this.Expr(Eq(local, ev.Domain, ev.Domain.Location, with));
                    var every = new Every { Key = ev.Key, Value = ev.Value, Domain = local, Body = this.Body(ev.Body), Location = ev.Location };
                    result.AddRange(extras);
                    result.Add(AstCopy.Expr(e, every, with));
                    break;
                }

                case Not n:
                    result.Add(AstCopy.Expr(e, new Not { Body = this.Body(n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location }, with));
                    break;
                case LogicalAnd la:
                    result.Add(AstCopy.Expr(e, new LogicalAnd { Lhs = this.Body(la.Lhs), Rhs = this.Body(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location }, with));
                    break;
                case LogicalOr lo:
                    result.Add(AstCopy.Expr(e, new LogicalOr { Lhs = this.Body(lo.Lhs), Rhs = this.Body(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location }, with));
                    break;

                    // Upstream has no case for `some` declarations (RewriteLocalVars removed them): they are dropped.
            }

            return result;
        }

        private (List<Expr> Support, Term Output) Term(Term t)
        {
            var support = new List<Expr>();
            switch (t.Value)
            {
                case Call c:
                {
                    var terms = c.Terms.ToList();
                    for (var i = 1; i < terms.Count; i++)
                    {
                        (var extras, terms[i]) = this.Term(terms[i]);
                        support.AddRange(extras);
                    }

                    var output = AstCopy.VarTerm(gen.Generate(), t.Location);
                    support.Add(new Expr { Terms = new CallTerms([.. terms, output]) { Location = t.Location }, Generated = true, Location = t.Location });
                    return (support, output);
                }

                case Ref r:
                {
                    var terms = r.Terms.ToList();
                    for (var i = 0; i < terms.Count; i++)
                    {
                        (var extras, terms[i]) = this.Term(terms[i]);
                        support.AddRange(extras);
                    }

                    // `[1, 2, 3][i]` becomes `__localN__ = [1, 2, 3]; __localN__[i]`.
                    if (terms[0].Value is ArrayValue or ObjectValue or SetValue or ArrayComprehension or SetComprehension or                     ObjectComprehension)
                    {
                        var eq = Generate(gen, terms[0]);
                        support.Add(eq);
                        terms[0] = AstCopy.Operand(eq, 0);
                    }

                    return (support, AstCopy.Value(t, new Ref(terms)));
                }

                case ArrayValue a:
                    return (support, AstCopy.Value(t, new ArrayValue([.. a.Elements.Select(x => this.Collect(x, support))])));
                case SetValue s:
                    return (support, AstCopy.Value(t, new SetValue([.. s.Elements.Select(x => this.Collect(x, support))])));
                case ObjectValue o:
                    return (support, AstCopy.Value(t, new ObjectValue([.. o.Items.Select(i => new ObjectItem(this.Collect(i.Key, support), this.Collect(i.Value, support)))])));
                case ArrayComprehension ac:
                {
                    var (extras, term) = this.Term(ac.Term);
                    return (support, AstCopy.Value(t, new ArrayComprehension(term, this.Body(AppendToBody(ac.Body, extras)))));
                }

                case SetComprehension sc:
                {
                    var (extras, term) = this.Term(sc.Term);
                    return (support, AstCopy.Value(t, new SetComprehension(term, this.Body(AppendToBody(sc.Body, extras)))));
                }

                case ObjectComprehension oc:
                {
                    var (keyExtras, key) = this.Term(oc.Key);
                    var body = AppendToBody(oc.Body, keyExtras);
                    var (valueExtras, value) = this.Term(oc.Value);
                    return (support, AstCopy.Value(t, new ObjectComprehension(key, value, this.Body(AppendToBody(body, valueExtras)))));
                }

                default:
                    return (support, t);
            }
        }

        private Term Collect(Term t, List<Expr> support)
        {
            var (extras, output) = this.Term(t);
            support.AddRange(extras);
            return output;
        }
    }

    /// <summary>compile.go rewriteWithModifiersInBody over every body, outer bodies first (GenericTransformer).</summary>
    internal sealed class WithRewriter(LocalVarGenerator gen, BuiltinCatalog catalog, RuleTreeNode? ruleTree) : AstRebuilder
    {
        public List<Diagnostic> Errors { get; } = [];

        public override Body Body(Body body) => base.Body(this.RewriteBody(body));

        public Body RewriteBody(Body body)
        {
            var result = new List<Expr>();
            foreach (var e in body.Exprs)
            {
                var with = new List<With>();
                foreach (var w in e.With)
                {
                    var (eval, err, target, value) = this.Validate(w);
                    if (err is not null)
                    {
                        this.Errors.Add(err);
                        return body;
                    }

                    if (eval)
                    {
                        var eq = Generate(gen, value);
                        result.Add(eq);
                        value = AstCopy.Operand(eq, 0);
                    }

                    with.Add(new With { Target = target, Value = value, Location = w.Location });
                }

                result.Add(e.With.Count == 0 ? e : AstCopy.Expr(e, with: with));
            }

            return AstCopy.Body(result);
        }

        private static Term AsRef(Term t, Var v) => new(new Ref([new Term(v) { Location = t.Location }])) { Location = t.Location };

        private static bool HasPrefix(Term t, string root) => t.Value is Ref r && r.Terms[0].Value is Var v && v.Name == root;

        private (bool Eval, Diagnostic? Error, Term Target, Term Value) Validate(With w)
        {
            var (target, value) = (w.Target, w.Value);

            // Values that are builtins are rewritten to refs, not vars.
            if (value.Value is Var vv && catalog.Contains(vv.Name))
            {
                value = AsRef(value, vv);
            }

            var (isBuiltin, err) = this.IsBuiltinRefOrVar(target);
            if (err is not null)
            {
                return (false, err, target, value);
            }

            if (HasPrefix(target, "data"))
            {
                var r = (Ref)target.Value;
                var node = ruleTree;
                for (var i = 0; node is not null && i < r.Terms.Count - 1; i++)
                {
                    var child = node.Child(r.Terms[i].Value);
                    if (child is null)
                    {
                        break;
                    }

                    if (child.Values.Count > 0)
                    {
                        return (false, Diagnostic.Error(DiagnosticCodes.CompileError, "with keyword cannot partially replace virtual document(s)", target.Location), target, value);
                    }

                    node = child;
                }

                // Without a type environment yet, a target with args-taking rules is a function.
                if (node?.Child(r.Terms[^1].Value) is { } last && last.Values.Any(x => x.Head.Args.Count > 0))
                {
                    var (ok, ferr) = this.IsFunctionValue(value);
                    if (ferr is not null || ok)
                    {
                        return (false, ferr, target, value);
                    }
                }

                // A ref to a function (not a call) cannot be rewritten.
                if (value.Value is Ref vr && ruleTree?.Find(vr.Terms) is { } valueNode && valueNode.Values.Any(x => x.Head.Args.Count > 0))
                {
                    return (false, null, target, value);
                }
            }
            else if (HasPrefix(target, "input"))
            {
            }
            else if (isBuiltin)
            {
                if (target.Value is Var tv)
                {
                    target = AsRef(target, tv);
                }

                var targetRef = (Ref)target.Value;
                var bi = catalog.TryGet(RegoText.Format(targetRef), out var d) ? d : null;
                if (ValidateBuiltinTarget(bi!, targetRef, target.Location) is { } berr)
                {
                    return (false, berr, target, value);
                }

                var (ok, ferr) = this.IsFunctionValue(value);
                if (ferr is not null || ok)
                {
                    return (false, ferr, target, value);
                }
            }
            else
            {
                return (false, Diagnostic.Error(DiagnosticCodes.TypeError, "with keyword target must reference existing input, data, or a function", target.Location), target, value);
            }

            return (ComprehensionTermsStage.RequiresEval(value), null, target, value);
        }

        private static Diagnostic? ValidateBuiltinTarget(BuiltinDescriptor bi, Ref target, Location? location)
        {
            const string prefix = "with keyword replacing built-in function: ";
            if (bi.Name is "eq" or "rego.metadata.chain" or "rego.metadata.rule")
            {
                return Diagnostic.Error(DiagnosticCodes.CompileError, $"{prefix}replacement of \"{bi.Name}\" invalid", location);
            }

            if (target.Terms[0].Value is Var { Name: "internal" })
            {
                return Diagnostic.Error(DiagnosticCodes.CompileError, $"{prefix}replacement of internal function \"{RegoText.Format(target)}\" invalid", location);
            }

            if (bi.Relation)
            {
                return Diagnostic.Error(DiagnosticCodes.CompileError, $"{prefix}target must not be a relation", location);
            }

            return bi.Decl.Result is null ? Diagnostic.Error(DiagnosticCodes.CompileError, $"{prefix}target must not be a void function", location) : null;
        }

        // validateWithFunctionValue.
        private (bool Ok, Diagnostic? Error) IsFunctionValue(Term value) =>
            value.Value is Ref r && ruleTree?.Find(r.Terms) is not null ? (true, null) : this.IsBuiltinRefOrVar(value);

        // isBuiltinRefOrVar; no builtins are marked unsafe by default, so that error never fires here.
        private (bool Ok, Diagnostic? Error) IsBuiltinRefOrVar(Term term) =>
            term.Value is Ref or Var ? (catalog.Contains(RegoText.Format(term.Value)), null) : (false, null);
    }

    /// <summary>compile.go rewriteEquals over every expression.</summary>
    internal sealed class EqualsRewriter : AstRebuilder
    {
        public bool Modified { get; private set; }

        public override Expr Expr(Expr e)
        {
            var x = base.Expr(e);
            if (AstCopy.IsGlobalCall(x, "equal") && AstCopy.HasTwoOperands(x))
            {
                this.Modified = true;
                var ct = (CallTerms)x.Terms;
                return AstCopy.Expr(x, new CallTerms([AstCopy.Value(ct.Terms[0], new Ref([AstCopy.VarTerm("eq", ct.Terms[0].Location)])), ct.Terms[1], ct.Terms[2]]) { Location = ct.Location });
            }

            return x;
        }
    }

    /// <summary>compile.go rewriteDynamics: refs and comprehensions in operands are bound to generated vars first.</summary>
    internal sealed class DynamicsRewriter(LocalVarGenerator gen)
    {
        public Rule Rule(Rule r) =>
            ResolveRefsStage.CopyRule(r, r.Head, this.Body(r.Body), r.Else is null ? null : this.Rule(r.Else));

        public Body Body(Body body)
        {
            var result = new List<Expr>();
            foreach (var e in body.Exprs)
            {
                switch (e.Terms)
                {
                    case CallTerms when AstCopy.IsEquality(e):
                        if (!AstCopy.HasTwoOperands(e))
                        {
                            result.Add(e);
                            break;
                        }

                        var eq = ((CallTerms)e.Terms).Terms.ToList();
                        eq[1] = this.InTerm(e, eq[1], result);
                        eq[2] = this.InTerm(e, eq[2], result);
                        result.Add(AstCopy.Expr(e, new CallTerms(eq) { Location = e.Terms.Location }));
                        break;
                    case CallTerms ct:
                        var terms = ct.Terms.ToList();
                        for (var i = 1; i < terms.Count; i++)
                        {
                            terms[i] = this.One(e, terms[i], result);
                        }

                        result.Add(AstCopy.Expr(e, new CallTerms(terms) { Location = ct.Location }));
                        break;
                    case Every ev:
                        var domain = this.One(e, ev.Domain, result);
                        result.Add(AstCopy.Expr(e, new Every { Key = ev.Key, Value = ev.Value, Domain = domain, Body = this.Body(ev.Body), Location = ev.Location }));
                        break;
                    case Not n:
                        result.Add(AstCopy.Expr(e, new Not { Body = this.Body(n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location }));
                        break;
                    case LogicalAnd la:
                        result.Add(AstCopy.Expr(e, new LogicalAnd { Lhs = this.Body(la.Lhs), Rhs = this.Body(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location }));
                        break;
                    case LogicalOr lo:
                        result.Add(AstCopy.Expr(e, new LogicalOr { Lhs = this.Body(lo.Lhs), Rhs = this.Body(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location }));
                        break;
                    case Term t:
                        var term = this.InTerm(e, t, result);
                        result.Add(AstCopy.Expr(e, term));
                        break;
                    default:
                        result.Add(e);
                        break;
                }
            }

            return AstCopy.Body(result);
        }

        // rewriteDynamicsInTerm: a ref keeps its place, only its operands are hoisted.
        private Term InTerm(Expr original, Term term, List<Expr> result) => term.Value switch
        {
            Ref r => AstCopy.Value(term, new Ref([r.Terms[0], .. r.Terms.Skip(1).Select(x => this.One(original, x, result))])),
            ArrayComprehension ac => AstCopy.Value(term, new ArrayComprehension(ac.Term, this.Body(ac.Body))),
            SetComprehension sc => AstCopy.Value(term, new SetComprehension(sc.Term, this.Body(sc.Body))),
            ObjectComprehension oc => AstCopy.Value(term, new ObjectComprehension(oc.Key, oc.Value, this.Body(oc.Body))),
            _ => this.One(original, term, result),
        };

        // rewriteDynamicsOne.
        private Term One(Expr original, Term term, List<Expr> result)
        {
            switch (term.Value)
            {
                case Ref r:
                    var rewritten = AstCopy.Value(term, new Ref([r.Terms[0], .. r.Terms.Skip(1).Select(x => this.One(original, x, result))]));
                    return this.Bind(original, rewritten, result);
                case ArrayValue a:
                    return AstCopy.Value(term, new ArrayValue([.. a.Elements.Select(x => this.One(original, x, result))]));
                case ObjectValue o:
                    // Upstream iterates the object's sorted keys.
                    return AstCopy.Value(term, new ObjectValue([.. AstComparer.SortedItems(o).Select(i => new ObjectItem(this.One(original, i.Key, result), this.One(original, i.Value, result)))]));
                case SetValue s:
                    return AstCopy.Value(term, new SetValue([.. AstComparer.Sorted(s.Elements).Select(x => this.One(original, x, result))]));
                case ArrayComprehension ac:
                    return this.Bind(original, AstCopy.Value(term, new ArrayComprehension(ac.Term, this.Body(ac.Body))), result);
                case SetComprehension sc:
                    return this.Bind(original, AstCopy.Value(term, new SetComprehension(sc.Term, this.Body(sc.Body))), result);
                case ObjectComprehension oc:
                    return this.Bind(original, AstCopy.Value(term, new ObjectComprehension(oc.Key, oc.Value, this.Body(oc.Body))), result);
                default:
                    return term;
            }
        }

        private Term Bind(Expr original, Term term, List<Expr> result)
        {
            var eq = Generate(gen, term);
            result.Add(original.With.Count == 0 ? eq : AstCopy.Expr(eq, with: original.With));
            return AstCopy.Operand(eq, 0);
        }
    }
}
