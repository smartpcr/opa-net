// -----------------------------------------------------------------------
// <copyright file="SafetyStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (checkSafetyRuleHeads, checkSafetyRuleBodies,
// reorderBodyForSafety, bodySafetyTransformer, unsafeVarsInClosures, outputVarsForBody, outputVarsForExpr*,
// outputVarsForTerms, promoteUnsafeOperandBodyVars, unsafeImplicitBodyVars, unsafeVars, safetyErrorSlice,
// assignmentLHSVars, ruleScopes, sharedRuleRows) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>The <c>CheckSafetyRuleHeads</c> and <c>CheckSafetyRuleBodies</c> stages and the safety analysis they share.</summary>
internal static class SafetyStages
{
    private static readonly string[] FutureKeywords = ["in", "every", "contains", "if", "not", "and", "or"];

    /// <summary><c>CheckSafetyRuleHeads</c>: every head var must be bound by the body or the arguments.</summary>
    public static ICompilerStage CheckSafetyRuleHeads { get; } = new CompilerStage(StageNames.CheckSafetyRuleHeads, context =>
    {
        foreach (var module in context.SortedModules)
        {
            var scopes = new RuleScopes(module);
            foreach (var rule in module.Rules)
            {
                // Upstream's WalkRules: stopping on a rule skips only the rest of its else chain.
                for (var r = rule; r is not null && CheckHead(context, r, scopes); r = r.Else)
                {
                }
            }
        }
    });

    /// <summary><c>CheckSafetyRuleBodies</c>: reorders each body so its vars are bound before use, or reports them.</summary>
    public static ICompilerStage CheckSafetyRuleBodies { get; } = new CompilerStage(StageNames.CheckSafetyRuleBodies, context =>
    {
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            var scopes = new RuleScopes(module);
            var rules = module.Rules.Select(rule => CheckRuleChain(context, rule, scopes)).ToList();
            context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
        }
    });

    /// <summary>compile.go ReservedVars.</summary>
    public static VarSet ReservedVars() => new(["data", "input"]);

    /// <summary>SafetyCheckVisitorParamsWithArity: the safety params, promoting unbound vars out of implicit operand bodies.</summary>
    public static VarVisitorParams WithArity(Func<Ref, int> arity) => VarVisitorParams.Safety with
    {
        CustomVisit = (vis, v) => PromoteUnsafeOperandBodyVars(arity, vis, v),
    };

    /// <summary>reorderBodyForSafety: the body ordered so it binds vars before use, and the vars it cannot bind.</summary>
    public static (Body Body, UnsafeVars Unsafe) ReorderBodyForSafety(Func<Ref, int> arity, VarSet globals, Body body)
    {
        var parameters = WithArity(arity);
        var bodyVars = new VarVisitor(parameters);
        bodyVars.WalkBody(body);
        var safe = bodyVars.Vars.Intersect(globals);
        var unsafeVars = new UnsafeVars();

        foreach (var e in body.Exprs)
        {
            foreach (var v in VarVisitor.Collect(e, parameters))
            {
                if (!safe.Contains(v))
                {
                    unsafeVars.Add(e, v);
                }
            }
        }

        var reordered = new List<Expr>(body.Exprs.Count);
        var placed = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            var n = reordered.Count;
            foreach (var e in body.Exprs)
            {
                if (placed.Contains(e))
                {
                    continue;
                }

                var ovs = OutputVarsForExpr(e, arity, safe);
                var closures = new VarVisitor();
                UnsafeVarsInClosures(e, closures);
                var cv = closures.Vars.Intersect(bodyVars.Vars).Diff(globals);
                if (cv.Count > 0)
                {
                    var ob = OutputVarsForBody(reordered, arity, safe);
                    if (cv.DiffCount(ob) > 0)
                    {
                        var uv = cv.Diff(ob);
                        if (uv.SetEquals(ovs))
                        {
                            continue;
                        }

                        unsafeVars.Set(e, uv);
                    }
                }

                if (unsafeVars.TryGet(e, out var u))
                {
                    foreach (var v in u.ToList())
                    {
                        if (ovs.Contains(v) || safe.Contains(v))
                        {
                            u.Remove(v);
                        }
                    }

                    if (u.Count > 0)
                    {
                        continue;
                    }

                    unsafeVars.Remove(e);
                }

                reordered.Add(e);
                placed.Add(e);
                safe.Update(ovs);
            }

            if (reordered.Count == n)
            {
                break;
            }
        }

        var result = AstCopy.Body(reordered);

        // Check the closures, with the globals growing by each preceding expression's vars.
        var xform = new BodySafetyTransformer(arity, globals.Copy(), unsafeVars);
        var globalsVis = new VarVisitor(parameters, xform.Globals);
        var exprs = new List<Expr>(result.Exprs.Count);
        for (var i = 0; i < result.Exprs.Count; i++)
        {
            if (i > 0)
            {
                globalsVis.Walk(result.Exprs[i - 1]);
            }

            xform.Current = result.Exprs[i];
            exprs.Add(xform.VisitExpr(result.Exprs[i]));
        }

        return (new Body(exprs), unsafeVars);
    }

    /// <summary>outputVarsForBody: the vars the body binds beyond <paramref name="safe"/>.</summary>
    public static VarSet OutputVarsForBody(IEnumerable<Expr> body, Func<Ref, int> arity, VarSet safe)
    {
        var o = safe.Copy();
        foreach (var e in body)
        {
            o.Update(OutputVarsForExpr(e, arity, o));
        }

        return o.Diff(safe);
    }

    /// <summary>outputVarsForExpr: the vars <paramref name="expr"/> binds given the <paramref name="safe"/> vars.</summary>
    public static VarSet OutputVarsForExpr(Expr expr, Func<Ref, int> arity, VarSet safe)
    {
        if (expr.Negated || expr.Terms is Not)
        {
            return new VarSet();
        }

        foreach (var with in expr.With)
        {
            if (VarVisitor.Collect(with, VarVisitorParams.Safety).DiffCount(safe) > 0)
            {
                return new VarSet();
            }
        }

        switch (expr.Terms)
        {
            case Term { Value: TemplateString }:
                return new VarSet();
            case Term:
                return OutputVarsForTerms(expr, safe);
            case CallTerms ct:
                if (AstCopy.IsEquality(expr))
                {
                    return OutputVarsForExprEq(expr, safe);
                }

                if (ct.Terms[0].Value is not Ref op)
                {
                    return new VarSet();
                }

                var ar = arity(op);
                return ar < 0 ? new VarSet() : OutputVarsForExprCall(expr, ar, safe, ct.Terms);
            case Every ev:
                return OutputVarsForTerms(ev.Domain, safe);
            default:
                return new VarSet();
        }
    }

    /// <summary>outputVarsForExprEq: the vars a unification binds.</summary>
    public static VarSet OutputVarsForExprEq(Expr expr, VarSet safe)
    {
        if (!AstCopy.HasTwoOperands(expr))
        {
            return safe;
        }

        var output = OutputVarsForTerms(expr, safe);
        output.Update(safe);
        if (expr.FromAssignment)
        {
            // The LHS of := is a pure output, so it cannot make the RHS safe (upstream issue #3546).
            AstVisitor.WalkVars(AstCopy.Operand(expr, 0), v => output.Remove(v.Name));
        }

        output.Update(Unifier.Unify(output, AstCopy.Operand(expr, 0), AstCopy.Operand(expr, 1)));
        return output.Diff(safe);
    }

    /// <summary>outputVarsForExprCall: a call binds its output arguments once its inputs are safe.</summary>
    public static VarSet OutputVarsForExprCall(Expr expr, int arity, VarSet safe, IReadOnlyList<Term> terms)
    {
        var output = OutputVarsForTerms(expr, safe);
        var numInputTerms = arity + 1;
        if (numInputTerms >= terms.Count)
        {
            return output;
        }

        var inputs = new VarVisitor(VarVisitorParams.Outputs);
        inputs.WalkTerms(terms.Take(numInputTerms));
        if (inputs.Vars.Any(v => !output.Contains(v) && !safe.Contains(v)))
        {
            return new VarSet();
        }

        var outputs = new VarVisitor(VarVisitorParams.Outputs);
        outputs.WalkTerms(terms.Skip(numInputTerms));
        output.Update(outputs.Vars);
        return output;
    }

    /// <summary>outputVarsForTerms: the vars of the non-ground refs under <paramref name="node"/> whose heads are safe.</summary>
    public static VarSet OutputVarsForTerms(object node, VarSet safe)
    {
        var output = new VarSet();
        new AstVisitor(x =>
        {
            if (x is not Term t)
            {
                return false;
            }

            switch (t.Value)
            {
                case ArrayComprehension or ObjectComprehension or SetComprehension or TemplateString:
                    return true;
                case Ref r:
                    if (!Unifier.IsRefSafe(r, safe))
                    {
                        return true;
                    }

                    if (!RegoText.IsGround(r))
                    {
                        var vis = new VarVisitor(new VarVisitorParams { SkipRefHead = true });
                        vis.WalkRef(r);
                        output.Update(vis.Vars);
                    }

                    break;
            }

            return false;
        }).Walk(node);
        return output;
    }

    /// <summary>unsafeImplicitBodyVars: the vars of an implicit operand body that the body itself does not bind.</summary>
    public static VarSet UnsafeImplicitBodyVars(Body body, Func<Ref, int> arity)
    {
        var result = new VarSet();
        if (body.Exprs.Count == 0)
        {
            return result;
        }

        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in body.Exprs)
        {
            foreach (var v in VarVisitor.Collect(e, VarVisitorParams.Safety))
            {
                occurrences[v] = occurrences.GetValueOrDefault(v) + 1;
            }
        }

        if (body.Exprs.Count == 1)
        {
            result.Update(occurrences.Keys);
            return result;
        }

        var safe = ReservedVars();
        safe.Update(occurrences.Keys);
        foreach (var e in body.Exprs.Where(AstCopy.IsEquality))
        {
            for (var i = 0; i < 2; i++)
            {
                if (AstCopy.Operand(e, i).Value is Var v)
                {
                    safe.Remove(v.Name);
                }
            }
        }

        var bindings = new VarSet();
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var e in body.Exprs.Where(AstCopy.IsEquality))
            {
                foreach (var v in OutputVarsForExprEq(e, safe))
                {
                    if (!bindings.Contains(v))
                    {
                        bindings.Add(v);
                        safe.Add(v);
                        changed = true;
                    }
                }
            }
        }

        foreach (var e in body.Exprs)
        {
            if (e.Terms is not CallTerms ct || AstCopy.IsEquality(e) || ct.Terms[0].Value is not Ref op)
            {
                continue;
            }

            var ar = arity(op);
            if (ar < 0 || ar + 1 >= ct.Terms.Count)
            {
                continue;
            }

            var outputs = new VarVisitor(VarVisitorParams.Outputs);
            outputs.WalkTerms(ct.Terms.Skip(ar + 1));
            bindings.Update(outputs.Vars);
        }

        foreach (var (v, count) in occurrences)
        {
            if (!bindings.Contains(v) || count == 1)
            {
                result.Add(v);
            }
        }

        return result;
    }

    /// <summary>safetyErrorSlice: the diagnostics for a body's unsafe vars.</summary>
    public static List<Diagnostic> SafetyErrorSlice(UnsafeVars unsafeVars, IReadOnlyDictionary<string, string> rewritten, string scope)
    {
        var result = new List<Diagnostic>();
        if (unsafeVars.Count == 0)
        {
            return result;
        }

        var assignmentLhs = AssignmentLhsVars(unsafeVars, rewritten);
        string Original(string v) => rewritten.TryGetValue(v, out var w) ? w : v;

        var pairs = unsafeVars.Vars();
        var hasNonAssignmentLhs = pairs.Any(p =>
            !IsGenerated(Original(p.Var)) && !assignmentLhs.Contains(Original(p.Var)) && !assignmentLhs.Contains(p.Var));

        foreach (var (var, location) in pairs)
        {
            var v = Original(var);
            if (IsGenerated(v) || (hasNonAssignmentLhs && (assignmentLhs.Contains(v) || assignmentLhs.Contains(var))))
            {
                continue;
            }

            var message = FutureKeywords.Contains(v)
                ? $"var {v} is unsafe{scope} (hint: `import future.keywords.{v}` to import a future keyword)"
                : $"var {DisplayName(v)} is unsafe{scope}";
            result.Add(Diagnostic.Error(DiagnosticCodes.UnsafeVarError, message, location));
        }

        if (result.Count > 0)
        {
            return result;
        }

        // Only generated vars are unsafe: report the expressions, once per generated var.
        var seen = new VarSet();
        foreach (var (expr, vars) in unsafeVars.Entries.OrderBy(p => p.Expr.Location, LocationComparer.Instance))
        {
            var before = seen.Count;
            seen.Update(vars.Where(IsGenerated));
            if (seen.Count > before)
            {
                result.Add(Diagnostic.Error(DiagnosticCodes.UnsafeVarError, $"expression is unsafe{scope}", expr.Location));
            }
        }

        return result;
    }

    /// <summary>policy.go Var.IsGenerated.</summary>
    public static bool IsGenerated(string v) => v.StartsWith("__local", StringComparison.Ordinal);

    // policy.go Var.String: the parser's mangled wildcard names print as `_`.
    private static string DisplayName(string v) => v.StartsWith('$') ? "_" : v;

    private static bool CheckHead(CompilerContext context, Rule r, RuleScopes scopes)
    {
        if (!LocalVarStages.HeadMayHaveVars(r.Head))
        {
            return true;
        }

        var vis = new VarVisitor(VarVisitorParams.Safety);
        vis.WalkBody(r.Body);
        new VarVisitor(null, vis.Vars).WalkTerms(r.Head.Args);

        var hvs = new VarVisitor(new VarVisitorParams { SkipRefHead = true });
        hvs.Walk(r.Head);

        foreach (var v in hvs.Vars.Diff(vis.Vars).Sorted())
        {
            var location = hvs.Vars.LocationOf(v);
            var name = context.RewrittenVars.TryGetValue(v, out var w) ? w : v;
            if (!IsGenerated(name)
                && !context.Error(Diagnostic.Error(DiagnosticCodes.UnsafeVarError, $"var {DisplayName(name)} is unsafe{scopes.Scope(r)}", location)))
            {
                return false;
            }
        }

        return true;
    }

    private static Rule CheckRuleChain(CompilerContext context, Rule rule, RuleScopes scopes)
    {
        var chain = new List<Rule>();
        for (var r = rule; r is not null; r = r.Else)
        {
            chain.Add(r);
        }

        var bodies = chain.Select(r =>
        {
            var safe = ReservedVars();
            if (r.Head.Args.Count > 0)
            {
                new VarVisitor(new VarVisitorParams { SkipWildcardVars = true }, safe).WalkTerms(r.Head.Args);
            }

            var (reordered, unsafeVars) = ReorderBodyForSafety(context.GetArity, safe, r.Body);
            if (unsafeVars.Count == 0)
            {
                return reordered;
            }

            var errs = SafetyErrorSlice(unsafeVars, context.RewrittenVars, scopes.Scope(r));
            if (errs.Count > 0)
            {
                context.Error([.. errs]);
                return r.Body;
            }

            return reordered;
        }).ToList();

        Rule? next = null;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            next = ResolveRefsStage.CopyRule(chain[i], chain[i].Head, bodies[i], next);
        }

        return next!;
    }

    private static VarSet AssignmentLhsVars(UnsafeVars unsafeVars, IReadOnlyDictionary<string, string> rewritten)
    {
        var lhs = new VarSet();
        foreach (var (expr, _) in unsafeVars.Entries)
        {
            if (!expr.FromAssignment || !AstCopy.HasTwoOperands(expr))
            {
                continue;
            }

            AstVisitor.WalkVars(AstCopy.Operand(expr, 0), v =>
            {
                lhs.Add(v.Name);
                if (rewritten.TryGetValue(v.Name, out var w))
                {
                    lhs.Add(w);
                }
            });
        }

        return lhs;
    }

    // promoteUnsafeOperandBodyVars.
    private static bool PromoteUnsafeOperandBodyVars(Func<Ref, int> arity, VarVisitor vis, object v)
    {
        void Promote(Body body, bool explicitBody)
        {
            if (!explicitBody)
            {
                vis.Vars.Update(UnsafeImplicitBodyVars(body, arity));
            }
        }

        switch (v)
        {
            case Not n:
                Promote(n.Body, n.ExplicitBody);
                return true;
            case LogicalAnd la:
                Promote(la.Lhs, la.ExplicitLhs);
                Promote(la.Rhs, la.ExplicitRhs);
                return true;
            case LogicalOr lo:
                Promote(lo.Lhs, lo.ExplicitLhs);
                Promote(lo.Rhs, lo.ExplicitRhs);
                return true;
            default:
                return false;
        }
    }

    // unsafeVarsInClosures, over visit.go WalkClosures.
    private static void UnsafeVarsInClosures(Expr e, VarVisitor vis) =>
        new AstVisitor(x =>
        {
            switch (x)
            {
                case Every ev:
                    vis.WalkBody(ev.Body);
                    return true;
                case LogicalAnd la:
                    vis.WalkBody(la.Lhs);
                    vis.WalkBody(la.Rhs);
                    return true;
                case LogicalOr lo:
                    vis.WalkBody(lo.Lhs);
                    vis.WalkBody(lo.Rhs);
                    return true;
                case ArrayComprehension or ObjectComprehension or SetComprehension or Not:
                    vis.Walk(x);
                    return true;
                default:
                    return false;
            }
        }).Walk(e);

    private static VarSet EveryKeyValueVars(Every ev)
    {
        var vis = new VarVisitor();
        if (ev.Key is not null)
        {
            vis.WalkTerm(ev.Key);
        }

        vis.WalkTerm(ev.Value);
        return vis.Vars;
    }

    /// <summary>compile.go unsafeVars: the unsafe vars of each expression, by expression identity.</summary>
    internal sealed class UnsafeVars
    {
        private readonly Dictionary<Expr, VarSet> map = new(ReferenceEqualityComparer.Instance);
        private readonly List<Expr> order = [];

        public int Count => this.map.Count;

        public IEnumerable<(Expr Expr, VarSet Vars)> Entries => this.order.Where(this.map.ContainsKey).Select(e => (e, this.map[e]));

        public void Add(Expr e, string v)
        {
            if (!this.map.TryGetValue(e, out var set))
            {
                this.Set(e, set = new VarSet());
            }

            set.Add(v);
        }

        public void Set(Expr e, VarSet vars)
        {
            if (!this.order.Contains(e, ReferenceEqualityComparer.Instance))
            {
                this.order.Add(e);
            }

            this.map[e] = vars;
        }

        public bool TryGet(Expr e, out VarSet vars) => this.map.TryGetValue(e, out vars!);

        public void Remove(Expr e) => this.map.Remove(e);

        public void Update(UnsafeVars other)
        {
            foreach (var (e, vars) in other.Entries)
            {
                foreach (var v in vars)
                {
                    this.Add(e, v);
                }
            }
        }

        /// <summary>Each unsafe var with the earliest location of an expression it is unsafe in, sorted by location.</summary>
        public List<(string Var, Location? Location)> Vars()
        {
            var locations = new Dictionary<string, Location?>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (expr, vars) in this.Entries)
            {
                foreach (var v in vars)
                {
                    if (seen.Add(v) || LocationComparer.Instance.Compare(locations[v], expr.Location) > 0)
                    {
                        locations[v] = expr.Location;
                    }
                }
            }

            return [.. locations
                .OrderBy(p => p.Value, LocationComparer.Instance)
                .ThenBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => (p.Key, p.Value))];
        }
    }

    // bodySafetyTransformer: reorders the closures nested in an expression, recording what they cannot bind.
    private sealed class BodySafetyTransformer(Func<Ref, int> arity, VarSet globals, UnsafeVars unsafeVars)
    {
        public VarSet Globals { get; } = globals;

        public Expr Current { get; set; } = null!;

        public Expr VisitExpr(Expr e)
        {
            AstNode terms = e.Terms switch
            {
                Every ev => this.VisitEvery(ev),
                Not n => new Not { Body = this.ReorderClosure(new VarSet(), n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location },
                LogicalAnd la => new LogicalAnd
                {
                    Lhs = this.ReorderClosure(new VarSet(), la.Lhs),
                    Rhs = this.ReorderClosure(new VarSet(), la.Rhs),
                    ExplicitLhs = la.ExplicitLhs,
                    ExplicitRhs = la.ExplicitRhs,
                    Location = la.Location,
                },
                LogicalOr lo => new LogicalOr
                {
                    Lhs = this.ReorderClosure(new VarSet(), lo.Lhs),
                    Rhs = this.ReorderClosure(new VarSet(), lo.Rhs),
                    ExplicitLhs = lo.ExplicitLhs,
                    ExplicitRhs = lo.ExplicitRhs,
                    Location = lo.Location,
                },
                Term t => this.VisitTerm(t),
                CallTerms ct => new CallTerms([.. ct.Terms.Select(this.VisitTerm)]) { Location = ct.Location },
                _ => e.Terms,
            };

            if (e.Terms is Every or Not or LogicalAnd or LogicalOr)
            {
                return AstCopy.Expr(e, terms);
            }

            var with = e.With.Select(w => new With { Target = this.VisitTerm(w.Target), Value = this.VisitTerm(w.Value), Location = w.Location }).ToList();
            return AstCopy.Expr(e, terms, with);
        }

        private Every VisitEvery(Every ev)
        {
            this.Globals.Update(EveryKeyValueVars(ev));
            return new Every { Key = ev.Key, Value = ev.Value, Domain = ev.Domain, Body = this.ReorderClosure(new VarSet(), ev.Body), Location = ev.Location };
        }

        private Term VisitTerm(Term t)
        {
            AstValue value = t.Value switch
            {
                ObjectValue o when !RegoText.IsGround(o) => new ObjectValue([.. o.Items.Select(i => new ObjectItem(this.VisitTerm(i.Key), this.VisitTerm(i.Value)))]),
                SetValue s when !RegoText.IsGround(s) => new SetValue([.. s.Elements.Select(this.VisitTerm)]),
                ObjectValue or SetValue => t.Value,
                ArrayComprehension ac => new ArrayComprehension(ac.Term, this.ReorderClosure(VarVisitor.Collect(ac.Term), ac.Body)),
                SetComprehension sc => new SetComprehension(sc.Term, this.ReorderClosure(VarVisitor.Collect(sc.Term), sc.Body)),
                ObjectComprehension oc => new ObjectComprehension(oc.Key, oc.Value, this.ReorderClosure(KeyValueVars(oc), oc.Body)),
                ArrayValue a => new ArrayValue([.. a.Elements.Select(this.VisitTerm)]),
                Ref r => new Ref([.. r.Terms.Select(this.VisitTerm)]),
                Call c => new Call([.. c.Terms.Select(this.VisitTerm)]),
                TemplateString ts => new TemplateString([.. ts.Parts.Select(p => p is Term pt ? (AstNode)this.VisitTerm(pt) : this.VisitExpr((Expr)p))], ts.MultiLine),
                _ => t.Value,
            };
            return AstCopy.Value(t, value);
        }

        private static VarSet KeyValueVars(ObjectComprehension oc)
        {
            var tv = VarVisitor.Collect(oc.Key);
            tv.Update(VarVisitor.Collect(oc.Value));
            return tv;
        }

        // reorderComprehensionSafety.
        private Body ReorderClosure(VarSet tv, Body body)
        {
            var bv = new VarVisitor(WithArity(arity));
            bv.WalkBody(body);
            bv.Vars.Update(this.Globals);
            foreach (var v in tv.Diff(bv.Vars))
            {
                unsafeVars.Add(this.Current, v);
            }

            var (reordered, u) = ReorderBodyForSafety(arity, this.Globals, body);
            if (u.Count == 0)
            {
                return reordered;
            }

            unsafeVars.Update(u);
            return body;
        }
    }

    // ruleScopes: the " in rule ..." suffix, used only on rows that hold rules of more than one name.
    private sealed class RuleScopes(Module module)
    {
        private HashSet<int>? rows;

        public string Scope(Rule rule)
        {
            if (rule.Location is null)
            {
                return string.Empty;
            }

            this.rows ??= SharedRuleRows(module);
            return this.rows.Contains(rule.Location.Row) ? " in rule " + RegoText.Format(RegoText.GroundPrefix(rule.Head.Reference)) : string.Empty;
        }

        private static HashSet<int> SharedRuleRows(Module module)
        {
            var shared = new HashSet<int>();
            var first = new Dictionary<int, Ref>();
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    if (r.Location is null)
                    {
                        continue;
                    }

                    var name = RegoText.GroundPrefix(r.Head.Reference);
                    if (!first.TryGetValue(r.Location.Row, out var prev))
                    {
                        first[r.Location.Row] = name;
                    }
                    else if (!RegoText.Equal(prev, name))
                    {
                        shared.Add(r.Location.Row);
                    }
                }
            }

            return shared;
        }
    }
}
