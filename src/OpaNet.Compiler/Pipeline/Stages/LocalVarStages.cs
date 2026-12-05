// -----------------------------------------------------------------------
// <copyright file="LocalVarStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (initLocalVarGen, localVarGenerator, rewriteLocalVars,
// rewriteLocalVarsInRule, rewriteLocalArgVars, rewriteNestedHeadVarLocalTransform, localDeclaredVars,
// rewriteDeclaredVarsInBody and the rewriteDeclared* statement rewriters) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>compile.go localVarGenerator: <c>__localN__</c> names that do not occur in the modules.</summary>
internal sealed class LocalVarGenerator(VarSet exclude, string suffix = "")
{
    private int next;

    public static LocalVarGenerator ForModules(IEnumerable<Module> modules)
    {
        var vis = new VarVisitor();
        foreach (var m in modules)
        {
            vis.Walk(m);
        }

        return new LocalVarGenerator(vis.Vars);
    }

    public string Generate()
    {
        while (true)
        {
            var name = "__local" + suffix + this.next++ + "__";
            if (!exclude.Contains(name))
            {
                return name;
            }
        }
    }
}

/// <summary>The <c>InitLocalVarGen</c> and <c>RewriteLocalVars</c> stages.</summary>
internal static class LocalVarStages
{
    public const string ErrAssignInNegated = "cannot assign vars inside negated expression";
    public const string ErrAssignInAndOperand = "cannot assign vars inside implicit and operand";
    public const string ErrAssignInOrOperand = "cannot assign vars inside implicit or operand";

    /// <summary><c>InitLocalVarGen</c>.</summary>
    public static ICompilerStage InitLocalVarGen { get; } = new CompilerStage(StageNames.InitLocalVarGen, context =>
        context.LocalVarGen = LocalVarGenerator.ForModules(context.SortedModules));

    /// <summary><c>RewriteLocalVars</c>: <c>:=</c>, <c>some</c> and <c>every</c> declarations become unique generated vars.</summary>
    public static ICompilerStage RewriteLocalVars { get; } = new CompilerStage(StageNames.RewriteLocalVars, context =>
    {
        var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            var rules = module.Rules.Select(rule => RewriteRuleChain(context, gen, rule)).ToList();
            context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
        }
    });

    /// <summary>
    /// <c>RewriteRuleHeadRefs</c>: non-scalar, non-var head ref elements become generated vars bound in the body
    /// (<c>p.q[a.b] { ... }</c> to <c>p.q[__local0__] { ...; __local0__ = a.b }</c>). Else clauses are not visited,
    /// as upstream's callback stops WalkRules from descending into them.
    /// </summary>
    public static ICompilerStage RewriteRuleHeadRefs { get; } = new CompilerStage(StageNames.RewriteRuleHeadRefs, context =>
    {
        var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
        var features = context.Capabilities.Features;
        var anyRefs = features.Contains(CapabilityFeatures.RegoV1) || features.Contains(CapabilityFeatures.RegoV2);
        var stringPrefixRefs = anyRefs || features.Contains("rule_head_ref_string_prefixes");
        var generalRefs = anyRefs || features.Contains("rule_head_refs");
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            var rules = module.Rules.Select(rule => RewriteHeadRef(context, gen, rule, stringPrefixRefs, generalRefs)).ToList();
            context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
        }
    });

    private static Rule RewriteHeadRef(CompilerContext context, LocalVarGenerator gen, Rule rule, bool stringPrefixRefs, bool generalRefs)
    {
        var head = rule.Head;
        if (!stringPrefixRefs && !generalRefs && string.IsNullOrEmpty(head.Name))
        {
            context.Error(Diagnostic.Error(DiagnosticCodes.CompileError, $"rule heads with refs are not supported: {RegoText.Format(head.Reference)}", rule.Location));
            return rule;
        }

        var refTerms = head.Reference.Terms.ToList();
        var key = head.Key;
        var body = rule.Body.Exprs.ToList();
        var multiValue = head.Value is null && head.Key is not null;
        for (var i = 1; i < refTerms.Count; i++)
        {
            if (!generalRefs && (multiValue || i != refTerms.Count - 1) && refTerms[i].Value is not StringValue)
            {
                var message = $"rule heads with general refs (containing variables) are not supported: {RegoText.Format(head.Reference)}";
                if (!context.Error(Diagnostic.Error(DiagnosticCodes.TypeError, message, rule.Location)))
                {
                    break;
                }

                continue;
            }

            if (refTerms[i].Value is Var || RegoText.IsScalar(refTerms[i].Value))
            {
                continue;
            }

            // equalityFactory.Generate, then appendToBody.
            var other = refTerms[i];
            var local = AstCopy.VarTerm(gen.Generate(), other.Location);
            var eq = new Expr
            {
                Terms = new CallTerms([AstCopy.OperatorTerm("eq", null), local, other]),
                Generated = true,
                Location = other.Location,
            };
            if (i == refTerms.Count - 1 && key is not null && RegoText.Equal(key.Value, other.Value))
            {
                key = local;
            }

            refTerms[i] = local;
            if (body.Count == 1 && ResolveRefsStage.IsEmptyBody(rule.Body) && ReferenceEquals(body[0], rule.Body.Exprs[0]))
            {
                body[0] = eq;
            }
            else
            {
                body.Add(eq);
            }
        }

        if (key == head.Key && refTerms.SequenceEqual(head.Reference.Terms))
        {
            return rule;
        }

        var newHead = AstCopy.Head(head, reference: new Ref(refTerms), key: key);
        return ResolveRefsStage.CopyRule(rule, newHead, AstCopy.Body(body), rule.Else);
    }

    // policy.go headMayHaveVars.
    public static bool HeadMayHaveVars(Head head) =>
        head.Args.Any(a => !RegoText.IsScalar(a.Value))
        || (head.Key is not null && !RegoText.IsScalar(head.Key.Value))
        || (head.Value is not null && !RegoText.IsScalar(head.Value.Value))
        || head.Reference.Terms.Skip(1).Any(t => !RegoText.IsScalar(t.Value));

    private static Rule RewriteRuleChain(CompilerContext context, LocalVarGenerator gen, Rule rule)
    {
        var argsStack = new DeclaredVarStack();
        IReadOnlyList<Term>? args = null;
        if (rule.Head.Args.Count > 0)
        {
            var argErrors = new List<Diagnostic>();
            args = [.. rule.Head.Args.Select(a => RewriteArg(gen, argsStack, a, argErrors))];
            context.Error([.. argErrors]);
        }

        // Upstream's else clauses share the head's argument slice, so they see the rewritten args too.
        var chain = new List<Rule>();
        for (var r = rule; r is not null; r = r.Else)
        {
            chain.Add(args is not null && r.Head.Args.Count == args.Count ? ResolveRefsStage.CopyRule(r, AstCopy.Head(r.Head, args: args), r.Body, r.Else) : r);
        }

        var rewritten = new List<(Head Head, Body Body)>();
        foreach (var r in chain)
        {
            var (head, body, errs) = RewriteRule(context, gen, r, argsStack);
            rewritten.Add((head, body));
            if (!context.Error([.. errs]))
            {
                break;
            }
        }

        Rule? next = null;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            next = i < rewritten.Count
                ? ResolveRefsStage.CopyRule(chain[i], rewritten[i].Head, rewritten[i].Body, next)
                : ResolveRefsStage.CopyRule(chain[i], chain[i].Head, chain[i].Body, next);
        }

        return next!;
    }

    private static (Head Head, Body Body, List<Diagnostic> Errors) RewriteRule(CompilerContext context, LocalVarGenerator gen, Rule rule, DeclaredVarStack argsStack)
    {
        var onlyScalars = !HeadMayHaveVars(rule.Head);
        var head = rule.Head;
        if (!onlyScalars)
        {
            var headErrors = new List<Diagnostic>();
            head = AstCopy.Head(
                head,
                args: [.. head.Args.Select(t => NestedHead(context, gen, t, headErrors))],
                key: head.Key is null ? null : NestedHead(context, gen, head.Key, headErrors),
                value: head.Value is null ? null : NestedHead(context, gen, head.Value, headErrors));
            context.Error([.. headErrors]);
        }

        var stack = argsStack.Copy();
        if (!ResolveRefsStage.IsEmptyBody(rule.Body))
        {
            // Body vars named like builtins get fresh locals (issue #3729).
            var bodyVars = new VarVisitor(new VarVisitorParams { SkipRefCallHead = true, SkipClosures = true });
            bodyVars.WalkBody(rule.Body);
            var declaredInBody = ResolveRefsStage.Resolver.DeclaredBodyVars(rule.Body);
            var withVars = new VarVisitor(new VarVisitorParams { SkipRefCallHead = true });
            new AstVisitor(x =>
            {
                if (x is With w)
                {
                    withVars.Walk(w.Target.Value);
                    withVars.Walk(w.Value.Value);
                }

                return false;
            }).Walk(rule);
            foreach (var v in bodyVars.Vars.Sorted())
            {
                if (context.Capabilities.Catalog.Contains(v) && !declaredInBody.Contains(v) && !withVars.Vars.Contains(v) && !stack.Declared(v, out _))
                {
                    stack.Insert(v, gen.Generate(), Occurrence.Seen);
                }
            }
        }

        var rewriter = new LocalVarRewriter(gen, stack);
        var body = rewriter.RewriteBody(rule.Body);
        foreach (var (k, v) in stack.Rewritten)
        {
            context.RewrittenVars[k] = v;
        }

        if (onlyScalars)
        {
            return (head, body, rewriter.Errors);
        }

        var declared = stack.Peek().Vars;
        string? Map(string v) => declared.GetValueOrDefault(v);
        head = AstCopy.Head(
            head,
            reference: new Ref([head.Reference.Terms[0], .. head.Reference.Terms.Skip(1).Select(t => AstCopy.MapVars(t, Map))]),
            args: [.. head.Args.Select(t => AstCopy.MapVars(t, Map))],
            key: head.Key is null ? null : AstCopy.MapVars(head.Key, Map),
            value: head.Value is null ? null : AstCopy.MapVars(head.Value, Map));
        return (head, body, rewriter.Errors);
    }

    // compile.go ruleArgLocalRewriter.
    private static Term RewriteArg(LocalVarGenerator gen, DeclaredVarStack stack, Term t, List<Diagnostic> errors)
    {
        switch (t.Value)
        {
            case Var v:
                if (stack.Declared(v.Name, out var gv))
                {
                    stack.Seen(v.Name);
                }
                else
                {
                    gv = gen.Generate();
                    stack.Insert(v.Name, gv, Occurrence.Arg);
                }

                return AstCopy.Value(t, new Var(gv));
            case ObjectValue o:
                return AstCopy.Value(t, new ObjectValue([.. o.Items.Select(i => new ObjectItem(i.Key, RewriteArg(gen, stack, i.Value, errors)))]));
            case Call:
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, "rule arguments cannot contain calls", t.Location));
                return t;
            case Ref r:
                return AstCopy.Value(t, new Ref([.. r.Terms.Select(x => RewriteArg(gen, stack, x, errors))]));
            case ArrayValue a:
                return AstCopy.Value(t, new ArrayValue([.. a.Elements.Select(x => RewriteArg(gen, stack, x, errors))]));
            default:
                return t;
        }
    }

    // compile.go rewriteNestedHeadVarLocalTransform: comprehensions in the head are rewritten with their own scope.
    private static Term NestedHead(CompilerContext context, LocalVarGenerator gen, Term t, List<Diagnostic> errors)
    {
        if (RegoText.IsScalar(t.Value))
        {
            return t;
        }

        var rewriter = new LocalVarRewriter(gen, new DeclaredVarStack());
        AstValue value = t.Value switch
        {
            ObjectValue o when !RegoText.IsGround(o) => new ObjectValue([.. o.Items.Select(i => new ObjectItem(NestedHead(context, gen, i.Key, errors), NestedHead(context, gen, i.Value, errors)))]),
            SetValue s when !RegoText.IsGround(s) => new SetValue([.. s.Elements.Select(e => NestedHead(context, gen, e, errors))]),
            ArrayComprehension or SetComprehension or ObjectComprehension => rewriter.WalkTerm(t).Value,
            TemplateString ts => new TemplateString([.. ts.Parts.Select(p => p is Expr e ? rewriter.Scoped(() => rewriter.WalkExpr(e)) : p)], ts.MultiLine),
            Ref r => new Ref([.. r.Terms.Select(x => NestedHead(context, gen, x, errors))]),
            ArrayValue a => new ArrayValue([.. a.Elements.Select(x => NestedHead(context, gen, x, errors))]),
            Call c => new Call([.. c.Terms.Select(x => NestedHead(context, gen, x, errors))]),
            _ => t.Value,
        };
        errors.AddRange(rewriter.Errors);
        foreach (var (k, v) in rewriter.Stack.Rewritten)
        {
            context.RewrittenVars[k] = v;
        }

        return AstCopy.Value(t, value);
    }
}

/// <summary>compile.go varOccurrence.</summary>
internal enum Occurrence
{
    New,
    Arg,
    Seen,
    Assigned,
    Declared,
}

/// <summary>compile.go localDeclaredVars: a stack of scopes mapping user vars to their generated names.</summary>
internal sealed class DeclaredVarStack
{
    private readonly List<Scope> scopes = [new()];

    public Dictionary<string, string> Rewritten { get; } = new(StringComparer.Ordinal);

    /// <summary>localDeclaredVars.Copy; like upstream, every scope's entries are merged into the first.</summary>
    public DeclaredVarStack Copy()
    {
        var copy = new DeclaredVarStack();
        for (var i = 1; i < this.scopes.Count; i++)
        {
            copy.scopes.Add(new Scope());
        }

        foreach (var s in this.scopes)
        {
            foreach (var (k, v) in s.Vars)
            {
                copy.scopes[0].Vars[k] = v;
            }

            foreach (var (k, v) in s.Occurrences)
            {
                copy.scopes[0].Occurrences[k] = v;
            }

            foreach (var (k, v) in s.Counts)
            {
                copy.scopes[0].Counts[k] = v;
            }
        }

        foreach (var (k, v) in this.Rewritten)
        {
            copy.Rewritten[k] = v;
        }

        return copy;
    }

    public void Push() => this.scopes.Add(new Scope());

    public void Pop() => this.scopes.RemoveAt(this.scopes.Count - 1);

    public Scope Peek() => this.scopes[^1];

    public void Insert(string x, string y, Occurrence occurrence)
    {
        var s = this.scopes[^1];
        s.Vars[x] = y;
        s.Occurrences[x] = occurrence;
        s.Counts[x] = 1;
        if (x != y)
        {
            this.Rewritten[y] = x;
        }
    }

    public bool Declared(string x, out string y)
    {
        for (var i = this.scopes.Count - 1; i >= 0; i--)
        {
            if (this.scopes[i].Vars.TryGetValue(x, out y!))
            {
                return true;
            }
        }

        y = x;
        return false;
    }

    public Occurrence CurrentOccurrence(string x) => this.scopes[^1].Occurrences.GetValueOrDefault(x);

    public bool GlobalOccurrence(string x, out Occurrence occurrence)
    {
        for (var i = this.scopes.Count - 1; i >= 0; i--)
        {
            if (this.scopes[i].Occurrences.TryGetValue(x, out occurrence))
            {
                return true;
            }
        }

        occurrence = Occurrence.New;
        return false;
    }

    public void Seen(string x)
    {
        for (var i = this.scopes.Count - 1; i >= 0; i--)
        {
            if (this.scopes[i].Counts.TryGetValue(x, out var c))
            {
                this.scopes[i].Counts[x] = c + 1;
                return;
            }
        }

        this.scopes[^1].Counts[x] = 1;
    }

    internal sealed class Scope
    {
        public Dictionary<string, string> Vars { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Occurrence> Occurrences { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);
    }
}

/// <summary>
/// compile.go rewriteDeclaredVarsInBody and friends. Nodes are rebuilt in upstream's walk order, so the stateful
/// scope stack sees the same sequence of vars as upstream's in-place rewrite.
/// </summary>
internal sealed class LocalVarRewriter(LocalVarGenerator gen, DeclaredVarStack stack)
{
    public DeclaredVarStack Stack => stack;

    public List<Diagnostic> Errors { get; } = [];

    public T Scoped<T>(Func<T> f)
    {
        stack.Push();
        try
        {
            return f();
        }
        finally
        {
            stack.Pop();
        }
    }

    public Body RewriteBody(Body body)
    {
        var cpy = new List<Expr>();
        foreach (var e in body.Exprs)
        {
            Expr? r = e.Terms switch
            {
                CallTerms when AstCopy.IsAssignment(e) => this.RewriteAssignment(e),
                SomeDecl => this.RewriteSome(e),
                Every => this.RewriteEvery(e),
                Not => this.RewriteNot(e),
                LogicalAnd or LogicalOr => this.RewriteLogical(e),
                _ => this.WalkExpr(e),
            };
            if (r is not null)
            {
                cpy.Add(r);
            }
        }

        if (cpy.Count == 0)
        {
            cpy.Add(AstCopy.TrueExpr(0));
        }

        return AstCopy.Body(cpy);
    }

    // compile.go rewriteDeclaredVarsInExpr: a generic walk with the term and with-modifier rewriters.
    public Expr WalkExpr(Expr e)
    {
        AstNode terms = e.Terms switch
        {
            Term t => this.WalkTerm(t),
            CallTerms ct => new CallTerms([.. ct.Terms.Select(this.WalkTerm)]) { Location = ct.Location },
            SomeDecl sd => new SomeDecl { Symbols = [.. sd.Symbols.Select(this.WalkTerm)], Location = sd.Location },
            Every ev => this.WalkEvery(ev),
            Not n => new Not { Body = this.WalkBody(n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location },
            LogicalAnd la => new LogicalAnd { Lhs = this.WalkBody(la.Lhs), Rhs = this.WalkBody(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location },
            LogicalOr lo => new LogicalOr { Lhs = this.WalkBody(lo.Lhs), Rhs = this.WalkBody(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location },
            _ => e.Terms,
        };
        return AstCopy.Expr(e, terms, [.. e.With.Select(this.WalkWith)]);
    }

    // compile.go rewriteDeclaredVarsInTerm, applied over a term and (unless it stops) its children.
    public Term WalkTerm(Term t)
    {
        switch (t.Value)
        {
            case Var v:
                if (stack.Declared(v.Name, out var gv))
                {
                    stack.Seen(v.Name);
                    return gv == v.Name ? t : AstCopy.Value(t, new Var(gv));
                }

                if (stack.CurrentOccurrence(v.Name) == Occurrence.New)
                {
                    stack.Insert(v.Name, v.Name, Occurrence.Seen);
                }

                return t;
            case Ref r when IsRootDocument(r, out var root):
                if (stack.GlobalOccurrence(root, out var occ) && occ != Occurrence.Seen && stack.Declared(root, out var rgv) && rgv != root)
                {
                    return AstCopy.Value(t, new Var(rgv));
                }

                return t;
            case Ref r:
                return AstCopy.Value(t, new Ref([.. r.Terms.Select(this.WalkTerm)]));
            case Call c:
                foreach (var name in AstVisitor.Vars(c.Terms[0]))
                {
                    if (stack.Declared(name, out var shadow) && shadow != name)
                    {
                        this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"called function {RegoText.Format(c.Terms[0])} shadowed", t.Location));
                        break;
                    }
                }

                return AstCopy.Value(t, new Call([.. c.Terms.Select(this.WalkTerm)]));
            case ObjectValue o:
                return AstCopy.Value(t, new ObjectValue([.. o.Items.Select(i => new ObjectItem(
                    RegoText.IsScalar(i.Key.Value) ? i.Key : this.WalkTerm(i.Key),
                    RegoText.IsScalar(i.Value.Value) ? i.Value : this.WalkTerm(i.Value)))]));
            case SetValue s:
                return AstCopy.Value(t, new SetValue([.. s.Elements.Select(e => RegoText.IsScalar(e.Value) ? e : this.WalkTerm(e))]));
            case ArrayValue a:
                return AstCopy.Value(t, new ArrayValue([.. a.Elements.Select(this.WalkTerm)]));
            case ArrayComprehension ac:
                return AstCopy.Value(t, this.Scoped(() =>
                {
                    var body = this.RewriteBody(ac.Body);
                    return new ArrayComprehension(this.WalkTerm(ac.Term), body);
                }));
            case SetComprehension sc:
                return AstCopy.Value(t, this.Scoped(() =>
                {
                    var body = this.RewriteBody(sc.Body);
                    return new SetComprehension(this.WalkTerm(sc.Term), body);
                }));
            case ObjectComprehension oc:
                return AstCopy.Value(t, this.Scoped(() =>
                {
                    var body = this.RewriteBody(oc.Body);
                    var key = this.WalkTerm(oc.Key);
                    return new ObjectComprehension(key, this.WalkTerm(oc.Value), body);
                }));
            case TemplateString ts:
                return AstCopy.Value(t, new TemplateString([.. ts.Parts.Select(p => p is Term pt ? (AstNode)this.WalkTerm(pt) : this.WalkExpr((Expr)p))], ts.MultiLine));
            default:
                return t;
        }
    }

    private static bool IsRootDocument(Ref r, out string name)
    {
        name = r.Terms[0].Value is Var v ? v.Name : string.Empty;
        return r.Terms.Count == 1 && name is "data" or "input";
    }

    private Body WalkBody(Body body) => new([.. body.Exprs.Select(this.WalkExpr)]);

    private Every WalkEvery(Every ev)
    {
        var key = ev.Key is null ? null : this.WalkTerm(ev.Key);
        var value = this.WalkTerm(ev.Value);
        var domain = this.WalkTerm(ev.Domain);
        return new Every { Key = key, Value = value, Domain = domain, Body = this.WalkBody(ev.Body), Location = ev.Location };
    }

    // compile.go rewriteDeclaredVarsInWithRecursive: a shadowed `input` is not replaced in the target.
    private With WalkWith(With w)
    {
        var target = this.WalkTerm(w.Target);
        if (stack.Declared("input", out var shadow))
        {
            if (target.Value is Var tv && tv.Name == shadow)
            {
                target = AstCopy.Value(target, new Ref([AstCopy.VarTerm("input")]));
            }
            else if (target.Value is Ref tr && tr.Terms[0].Value is Var hv && hv.Name == shadow)
            {
                target = AstCopy.Value(target, new Ref([AstCopy.Value(tr.Terms[0], new Var("input")), .. tr.Terms.Skip(1)]));
            }
        }

        return new With { Target = target, Value = this.WalkTerm(w.Value), Location = w.Location };
    }

    // compile.go rewriteDeclaredVar.
    private bool Declare(string v, Occurrence occurrence, Location? location, out string gv)
    {
        var message = stack.CurrentOccurrence(v) switch
        {
            Occurrence.Seen => $"var {v} referenced above",
            Occurrence.Assigned => $"var {v} assigned above",
            Occurrence.Declared => $"var {v} declared above",
            Occurrence.Arg => $"arg {v} redeclared",
            _ => null,
        };
        if (message is not null)
        {
            this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, message, location));
            gv = v;
            return false;
        }

        gv = gen.Generate();
        stack.Insert(v, gv, occurrence);
        return true;
    }

    // compile.go rewriteDeclaredAssignment: `lhs := rhs` becomes `lhs' = rhs` with fresh locals on the left.
    private Expr RewriteAssignment(Expr e)
    {
        if (e.Negated)
        {
            this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, LocalVarStages.ErrAssignInNegated, e.Location));
            return e;
        }

        if (!AstCopy.HasTwoOperands(e))
        {
            return e;
        }

        var before = this.Errors.Count;
        var ct = (CallTerms)e.Terms;
        var rhs = this.WalkTerm(ct.Terms[2]);
        var withs = e.With.Select(w => new With { Target = w.Target, Value = this.WalkTerm(w.Value), Location = w.Location }).ToList();
        var lhs = this.AssignTarget(ct.Terms[1]);
        if (this.Errors.Count != before)
        {
            return AstCopy.Expr(e, new CallTerms([ct.Terms[0], lhs, rhs]) { Location = ct.Location }, withs);
        }

        var op = AstCopy.OperatorTerm("eq", ct.Terms[0].Location);
        return AstCopy.Expr(e, new CallTerms([op, lhs, rhs]) { Location = ct.Location }, withs, fromAssignment: true);
    }

    private Term AssignTarget(Term t)
    {
        switch (t.Value)
        {
            case Var v:
                return this.Declare(v.Name, Occurrence.Assigned, t.Location, out var gv) ? AstCopy.Value(t, new Var(gv)) : t;
            case ArrayValue a:
                return AstCopy.Value(t, new ArrayValue([.. a.Elements.Select(this.AssignTarget)]));
            case ObjectValue o:
                return AstCopy.Value(t, new ObjectValue([.. o.Items.Select(i => new ObjectItem(i.Key, this.AssignTarget(i.Value)))]));
            case Ref r when IsRootDocument(r, out var root):
                return this.Declare(root, Occurrence.Assigned, t.Location, out var rgv) ? AstCopy.Value(t, new Var(rgv)) : t;
            default:
                this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"cannot assign to {ValueName(t.Value)}", t.Location));
                return t;
        }
    }

    // compile.go rewriteSomeDeclStatement: `some x` is dropped; `some k, v in xs` becomes `v = xs[k]`.
    private Expr? RewriteSome(Expr e)
    {
        var decl = (SomeDecl)e.Terms;
        foreach (var symbol in decl.Symbols)
        {
            switch (symbol.Value)
            {
                case Var v:
                    if (!this.Declare(v.Name, Occurrence.Declared, decl.Location, out _))
                    {
                        return null;
                    }

                    break;
                case Call c:
                    Term key, val, container;
                    if (c.Terms.Count == 4)
                    {
                        (key, val, container) = (c.Terms[1], c.Terms[2], c.Terms[3]);
                    }
                    else
                    {
                        (key, val, container) = (new Term(new Var(gen.Generate())), c.Terms[1], c.Terms[2]);
                    }

                    var boundVis = new VarVisitor(new VarVisitorParams { SkipRefHead = true, SkipObjectKeys = true, SkipClosures = true, SkipWildcardVars = true });
                    boundVis.WalkTerm(key);
                    boundVis.WalkTerm(val);
                    var domainVars = VarVisitor.Collect(container, new VarVisitorParams { SkipClosures = true, SkipWildcardVars = true });
                    var before = this.Errors.Count;
                    foreach (var v0 in boundVis.Vars.Intersect(domainVars).Sorted())
                    {
                        this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"var {v0} assigned before", decl.Location));
                    }

                    if (this.Errors.Count > before)
                    {
                        return null;
                    }

                    var op = new Term(new Ref([AstCopy.VarTerm("eq", symbol.Location)]));
                    var source = container.Value is Ref cr ? new Ref([.. cr.Terms, key]) : new Ref([container, key]);
                    var eq = AstCopy.Expr(e, new CallTerms([op, val, new Term(source)]));
                    foreach (var v0 in SafetyStages.OutputVarsForExprEq(eq, VarVisitor.Collect(container)).Sorted())
                    {
                        if (!this.Declare(v0, Occurrence.Declared, decl.Location, out _))
                        {
                            return null;
                        }
                    }

                    return this.WalkExpr(eq);
            }
        }

        return null;
    }

    // compile.go rewriteEveryStatement.
    private Expr? RewriteEvery(Expr e)
    {
        var every = (Every)e.Terms;
        var domain = this.WalkTerm(every.Domain);
        return this.Scoped(() =>
        {
            Term key;
            if (every.Key is null)
            {
                key = new Term(new Var(gen.Generate()));
            }
            else if (every.Key.Value is Var kv && !kv.IsWildcard)
            {
                if (!this.Declare(kv.Name, Occurrence.Declared, every.Location, out var kgv))
                {
                    return null;
                }

                key = AstCopy.Value(every.Key, new Var(kgv));
            }
            else
            {
                key = every.Key;
            }

            var value = every.Value;
            if (value.Value is Var vv && !vv.IsWildcard)
            {
                if (!this.Declare(vv.Name, Occurrence.Declared, every.Location, out var vgv))
                {
                    return null;
                }

                value = AstCopy.Value(value, new Var(vgv));
            }

            var body = this.RewriteBody(every.Body);
            return this.WalkExpr(AstCopy.Expr(e, new Every { Key = key, Value = value, Domain = domain, Body = body, Location = every.Location }));
        });
    }

    // compile.go rewriteNotStatement: only an explicit `not { ... }` body may declare vars.
    private Expr RewriteNot(Expr e)
    {
        var not = (Not)e.Terms;
        if (!not.ExplicitBody)
        {
            var before = this.Errors.Count;
            var implicitBody = this.RewriteImplicitBody(not.Body, LocalVarStages.ErrAssignInNegated);
            var ne = AstCopy.Expr(e, new Not { Body = implicitBody, Location = not.Location });
            return this.Errors.Count > before ? ne : this.WalkExpr(ne);
        }

        return this.Scoped(() =>
        {
            var body = this.RewriteBody(not.Body);
            return this.WalkExpr(AstCopy.Expr(e, new Not { Body = body, ExplicitBody = true, Location = not.Location }));
        });
    }

    // compile.go rewriteLogicalStatement.
    private Expr RewriteLogical(Expr e)
    {
        var before = this.Errors.Count;
        AstNode terms = e.Terms switch
        {
            LogicalAnd la => new LogicalAnd
            {
                Lhs = this.RewriteOperand(la.Lhs, la.ExplicitLhs, LocalVarStages.ErrAssignInAndOperand),
                Rhs = this.RewriteOperand(la.Rhs, la.ExplicitRhs, LocalVarStages.ErrAssignInAndOperand),
                ExplicitLhs = la.ExplicitLhs,
                ExplicitRhs = la.ExplicitRhs,
                Location = la.Location,
            },
            LogicalOr lo => new LogicalOr
            {
                Lhs = this.RewriteOperand(lo.Lhs, lo.ExplicitLhs, LocalVarStages.ErrAssignInOrOperand),
                Rhs = this.RewriteOperand(lo.Rhs, lo.ExplicitRhs, LocalVarStages.ErrAssignInOrOperand),
                ExplicitLhs = lo.ExplicitLhs,
                ExplicitRhs = lo.ExplicitRhs,
                Location = lo.Location,
            },
            _ => e.Terms,
        };
        var ne = AstCopy.Expr(e, terms);
        return this.Errors.Count > before ? ne : this.WalkExpr(ne);
    }

    private Body RewriteOperand(Body body, bool explicitBody, string message) =>
        explicitBody ? this.Scoped(() => this.RewriteBody(body)) : this.RewriteImplicitBody(body, message);

    // compile.go rewriteDeclaredVarsInImplicitBody: assignments there would bind nothing, so they are rejected.
    private Body RewriteImplicitBody(Body body, string message) => new([.. body.Exprs.Select(e =>
    {
        if (AstCopy.IsAssignment(e))
        {
            this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, message, e.Location));
            return e;
        }

        return e.Terms switch
        {
            Not => this.RewriteNot(e),
            LogicalAnd or LogicalOr => this.RewriteLogical(e),
            _ => e,
        };
    })]);

    // policy.go ValueName.
    private static string ValueName(AstValue v) => v switch
    {
        StringValue => "string",
        BooleanValue => "boolean",
        NumberValue => "number",
        NullValue => "null",
        Var => "var",
        ObjectValue => "object",
        SetValue => "set",
        Ref => "ref",
        Call => "call",
        ArrayValue => "array",
        ArrayComprehension => "arraycomprehension",
        ObjectComprehension => "objectcomprehension",
        SetComprehension => "setcomprehension",
        TemplateString => "templatestring",
        _ => string.Empty,
    };
}
