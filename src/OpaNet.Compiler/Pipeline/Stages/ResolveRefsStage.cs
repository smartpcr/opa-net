// -----------------------------------------------------------------------
// <copyright file="ResolveRefsStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (resolveAllRefs, getExports, storeGlobals, resolveRef,
// resolveRefsInRule/Body/Expr/With/Term, declaredVarStack, declaredBodyVars, isConstantRule) at commit 7c0ba9d
// (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>ResolveRefs</c>: rewrites references to imports and to rules of the same package into fully qualified
/// <c>data</c> refs, e.g. <c>bar[_]</c> under <c>import data.foo.bar</c> becomes <c>data.foo.bar[_]</c>.
/// </summary>
internal sealed class ResolveRefsStage : ICompilerStage
{
    /// <inheritdoc/>
    public string Name => StageNames.ResolveRefs;

    /// <inheritdoc/>
    public void Run(CompilerContext context)
    {
        // compile.go getExports: the ground prefixes of every rule's head ref, grouped by package path.
        var exports = new Dictionary<string, List<Ref>>(StringComparer.Ordinal);
        foreach (var module in context.SortedModules)
        {
            var key = RegoText.Format(module.Package.Path);
            if (!exports.TryGetValue(key, out var refs))
            {
                exports[key] = refs = [];
            }

            refs.AddRange(module.Rules.Select(r => RegoText.GroundPrefix(r.Head.Reference)));
        }

        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            var globals = StoreGlobals(module, exports.GetValueOrDefault(RegoText.Format(module.Package.Path)) ?? []);
            var resolver = new Resolver(globals);
            var rules = new List<Rule>(module.Rules.Count);
            var stop = false;
            foreach (var rule in module.Rules)
            {
                rules.Add(stop ? rule : this.ResolveChain(context, resolver, rule, ref stop));
            }

            context.SetModule(name, CopyModule(module, rules));
            if (stop)
            {
                return;
            }
        }
    }

    internal static Module CopyModule(Module module, IReadOnlyList<Rule> rules, IReadOnlyList<Import>? imports = null) => new()
    {
        Package = module.Package,
        Imports = imports ?? module.Imports,
        Annotations = module.Annotations,
        Rules = rules,
        Comments = module.Comments,
        RegoVersion = module.RegoVersion,
        Location = module.Location,
    };

    internal static Rule CopyRule(Rule rule, Head head, Body body, Rule? @else) => new()
    {
        Default = rule.Default,
        Head = head,
        Body = body,
        Else = @else,
        Annotations = rule.Annotations,
        Location = rule.Location,
    };

    // policy.go Import.Name.
    internal static string ImportName(Import import) => import.Alias ?? (import.Path.Value switch
    {
        Var v => v.Name,
        Ref { Terms.Count: 1 } r => ((Var)r.Terms[0].Value).Name,
        Ref r => r.Terms[^1].Value is StringValue s ? s.Value : RegoText.Format(r.Terms[^1].Value),
        _ => throw new InvalidOperationException("illegal import"),
    });

    private static Dictionary<string, Ref> StoreGlobals(Module module, List<Ref> rules) => Globals(module.Package, module.Imports, rules);

    // compile.go getGlobals.
    internal static Dictionary<string, Ref> Globals(Package package, IEnumerable<Import> imports, List<Ref> rules)
    {
        var globals = new Dictionary<string, Ref>(StringComparer.Ordinal);
        foreach (var reference in rules)
        {
            var v = ((Var)reference.Terms[0].Value).Name;
            globals.TryAdd(v, RegoText.Append(package.Path, new Term(new StringValue(v))));
        }

        foreach (var import in imports)
        {
            if (import.Path.Value is not Ref path)
            {
                continue;
            }

            if (path.Terms[0].Value is Var { Name: "future" or "rego" })
            {
                continue;
            }

            globals[ImportName(import)] = path;
        }

        return globals;
    }

    // compile.go isEmptyBody: a single `true` expression.
    internal static bool IsEmptyBody(Body body) =>
        body.Exprs.Count == 1 && body.Exprs[0].Terms is Term { Value: BooleanValue { Value: true } };

    // compile.go isConstantRule.
    internal static bool IsConstantRule(Rule rule) =>
        IsEmptyBody(rule.Body)
        && (rule.Head.Key is null || RegoText.IsConstant(rule.Head.Key.Value))
        && (rule.Head.Value is null || RegoText.IsConstant(rule.Head.Value.Value))
        && rule.Head.Reference.Terms.Skip(1).All(t => RegoText.IsConstant(t.Value))
        && rule.Head.Args.All(t => RegoText.IsConstant(t.Value));

    // WalkRules visits a rule and then its else chain (skipped when the rule fails); rebuild the chain from its tail.
    private Rule ResolveChain(CompilerContext context, Resolver resolver, Rule rule, ref bool stop)
    {
        var resolved = resolver.ResolveRule(rule, out var error);
        if (error is not null)
        {
            stop = !context.Error(Diagnostic.Error(DiagnosticCodes.CompileError, error, rule.Location));
            return rule;
        }

        var @else = rule.Else is null || stop ? rule.Else : this.ResolveChain(context, resolver, rule.Else, ref stop);
        return ReferenceEquals(resolved, rule) && ReferenceEquals(@else, rule.Else)
            ? rule
            : CopyRule(resolved, resolved.Head, resolved.Body, @else);
    }

    internal sealed class Resolver(Dictionary<string, Ref> globals)
    {
        private readonly List<HashSet<string>> ignore = [];

        public Rule ResolveRule(Rule rule, out string? error)
        {
            error = null;
            if (IsConstantRule(rule))
            {
                return rule;
            }

            // Walk args to collect vars; root documents cannot be shadowed by an arg.
            var vars = new HashSet<string>(StringComparer.Ordinal);
            string? err = null;
            AstVisitor? visitor = null;
            visitor = new AstVisitor(x =>
            {
                if (err is not null)
                {
                    return true;
                }

                switch (x)
                {
                    case Var v:
                        vars.Add(v.Name);
                        break;
                    case ObjectValue o:
                        foreach (var item in AstComparer.SortedItems(o))
                        {
                            visitor!.Walk(item.Value);
                        }

                        return true;
                    case SetValue or ArrayComprehension or SetComprehension or ObjectComprehension or Call:
                        return true;
                    case Term { Value: Ref { Terms.Count: 1 } r } when r.Terms[0].Value is Var { Name: "data" or "input" }:
                        err = $"args must not shadow {RegoText.Format(r)} (use a different variable name)";
                        return true;
                }

                return false;
            });
            foreach (var arg in rule.Head.Args)
            {
                visitor.Walk(arg);
            }

            if (err is not null)
            {
                error = err;
                return rule;
            }

            this.ignore.Clear();
            this.ignore.Add(vars);
            this.ignore.Add(DeclaredBodyVars(rule.Body));

            var head = rule.Head;
            var reference = head.Reference.Terms.Count <= 1
                ? head.Reference
                : new Ref([head.Reference.Terms[0], .. head.Reference.Terms.Skip(1).Select(this.ResolveTerm)]);
            var newHead = new Head
            {
                Name = head.Name,
                Reference = reference,
                Args = head.Args,
                Key = head.Key is null ? null : this.ResolveTerm(head.Key),
                Value = head.Value is null ? null : this.ResolveTerm(head.Value),
                Assign = head.Assign,
                Location = head.Location,
            };
            return CopyRule(rule, newHead, this.ResolveBody(rule.Body), rule.Else);
        }

        internal static HashSet<string> DeclaredBodyVars(Body body)
        {
            var vars = new HashSet<string>(StringComparer.Ordinal);
            new AstVisitor(x =>
            {
                switch (x)
                {
                    case Expr e when IsAssignment(e):
                        var lhs = ((CallTerms)e.Terms).Terms[1];
                        if (lhs.Value is Var v)
                        {
                            vars.Add(v.Name);
                        }
                        else
                        {
                            AstVisitor.WalkVars(lhs, w => vars.Add(w.Name));
                        }

                        break;
                    case Expr { Terms: SomeDecl decl }:
                        foreach (var symbol in decl.Symbols)
                        {
                            switch (symbol.Value)
                            {
                                case Var sv:
                                    vars.Add(sv.Name);
                                    break;
                                case Call call:
                                    var args = call.Terms.Skip(1).ToList();
                                    if (args.Count == 3)
                                    {
                                        AstVisitor.WalkVars(args[1], w => vars.Add(w.Name));
                                    }

                                    AstVisitor.WalkVars(args[0], w => vars.Add(w.Name));
                                    break;
                            }
                        }

                        break;
                    case ArrayComprehension or SetComprehension or ObjectComprehension:
                        return true;
                }

                return false;
            }).Walk(body);
            return vars;
        }

        // policy.go Expr.IsAssignment with validEqAssignArgCount: `assign(lhs, rhs)`.
        private static bool IsAssignment(Expr e) =>
            e.Terms is CallTerms { Terms.Count: 3 } c && c.Terms[0].Value is Ref { Terms.Count: 1 } op && op.Terms[0].Value is Var { Name: "assign" };

        private bool Ignored(string name)
        {
            for (var i = this.ignore.Count - 1; i >= 0; i--)
            {
                if (this.ignore[i].Contains(name))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGlobal(string name, out Ref global) =>
            globals.TryGetValue(name, out global!) && !this.Ignored(name);

        private static Ref Relocate(Ref global, Location? location) =>
            new([.. global.Terms.Select(t => new Term(t.Value) { Location = location })]);

        private Body ResolveBody(Body body) =>
            IsEmptyBody(body) ? body : new Body([.. body.Exprs.Select(this.ResolveExpr)]);

        /// <summary>compile.go queryCompiler.resolveRefs: vars the query declares are not resolved.</summary>
        public Body ResolveQuery(Body body)
        {
            this.ignore.Clear();
            this.ignore.Add(DeclaredBodyVars(body));
            return new Body([.. body.Exprs.Select(this.ResolveExpr)]);
        }

        private Expr ResolveExpr(Expr expr)
        {
            AstNode terms = expr.Terms switch
            {
                Term t => this.ResolveTerm(t),
                CallTerms c => new CallTerms([.. c.Terms.Select(this.ResolveTerm)]) { Location = c.Location },
                SomeDecl { Symbols: [{ Value: Call call }] } s =>
                    new SomeDecl { Symbols = [new Term(new Call([.. call.Terms.Select(this.ResolveTerm)])) { Location = s.Symbols[0].Location }], Location = s.Location },
                Every ev => this.ResolveEvery(ev),
                Not n => new Not { Body = this.ResolveBody(n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location },
                LogicalAnd la => new LogicalAnd { Lhs = this.ResolveBody(la.Lhs), Rhs = this.ResolveBody(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location },
                LogicalOr lo => new LogicalOr { Lhs = this.ResolveBody(lo.Lhs), Rhs = this.ResolveBody(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location },
                var other => other,
            };
            return new Expr
            {
                Index = expr.Index,
                Negated = expr.Negated,
                Generated = expr.Generated,
                Terms = terms,
                With = [.. expr.With.Select(w => new With { Target = this.ResolveTerm(w.Target), Value = this.ResolveTerm(w.Value), Location = w.Location })],
                Location = expr.Location,
            };
        }

        private Every ResolveEvery(Every ev)
        {
            var vars = new HashSet<string>(StringComparer.Ordinal);
            if (ev.Key is not null)
            {
                AstVisitor.WalkVars(ev.Key, v => vars.Add(v.Name));
            }

            AstVisitor.WalkVars(ev.Value, v => vars.Add(v.Name));
            this.ignore.Add(vars);
            var result = new Every
            {
                Key = ev.Key,
                Value = ev.Value,
                Domain = this.ResolveTerm(ev.Domain),
                Body = this.ResolveBody(ev.Body),
                Location = ev.Location,
            };
            this.ignore.RemoveAt(this.ignore.Count - 1);
            return result;
        }

        private Term ResolveTerm(Term term)
        {
            switch (term.Value)
            {
                case Var v when this.TryGlobal(v.Name, out var global):
                    return new Term(Relocate(global, term.Location)) { Location = term.Location };
                case Ref r when this.NeedsResolve(r):
                    return new Term(this.ResolveRef(r)) { Location = term.Location };
                case ObjectValue o:
                    return new Term(new ObjectValue([.. o.Items.Select(i => new ObjectItem(this.ResolveTerm(i.Key), this.ResolveTerm(i.Value)))])) { Location = term.Location };
                case ArrayValue a:
                    return new Term(new ArrayValue([.. a.Elements.Select(this.ResolveTerm)])) { Location = term.Location };
                case Call c:
                    return new Term(new Call([.. c.Terms.Select(this.ResolveTerm)])) { Location = term.Location };
                case SetValue s:
                    return new Term(new SetValue([.. s.Elements.Select(this.ResolveTerm)])) { Location = term.Location };
                case ArrayComprehension ac:
                    return this.InScope(ac.Body, () => new Term(new ArrayComprehension(this.ResolveTerm(ac.Term), this.ResolveBody(ac.Body))) { Location = term.Location });
                case ObjectComprehension oc:
                    return this.InScope(oc.Body, () => new Term(new ObjectComprehension(this.ResolveTerm(oc.Key), this.ResolveTerm(oc.Value), this.ResolveBody(oc.Body))) { Location = term.Location });
                case SetComprehension sc:
                    return this.InScope(sc.Body, () => new Term(new SetComprehension(this.ResolveTerm(sc.Term), this.ResolveBody(sc.Body))) { Location = term.Location });
                case TemplateString ts:
                    return new Term(new TemplateString([.. ts.Parts.Select(p => p is Expr e ? (AstNode)this.ResolveExpr(e) : p)], ts.MultiLine)) { Location = term.Location };
                default:
                    return term;
            }
        }

        private Term InScope(Body body, Func<Term> f)
        {
            this.ignore.Add(DeclaredBodyVars(body));
            var result = f();
            this.ignore.RemoveAt(this.ignore.Count - 1);
            return result;
        }

        // compile.go refNeedsResolve.
        private bool NeedsResolve(Ref r)
        {
            if (r.Terms[0].Value is not Var head)
            {
                return true;
            }

            if (this.TryGlobal(head.Name, out _))
            {
                return true;
            }

            return r.Terms.Skip(1).Any(t => !RegoText.IsScalar(t.Value));
        }

        // compile.go resolveRef.
        private Ref ResolveRef(Ref r)
        {
            var result = new List<Term>(r.Terms.Count);
            for (var i = 0; i < r.Terms.Count; i++)
            {
                var x = r.Terms[i];
                switch (x.Value)
                {
                    case Var v when this.TryGlobal(v.Name, out var global):
                        var copy = Relocate(global, x.Location);
                        if (i == 0)
                        {
                            result.AddRange(copy.Terms);
                        }
                        else
                        {
                            result.Add(new Term(copy) { Location = x.Location });
                        }

                        break;
                    case Ref or ArrayValue or ObjectValue or SetValue or ArrayComprehension or SetComprehension or ObjectComprehension or Call:
                        result.Add(this.ResolveTerm(x));
                        break;
                    default:
                        result.Add(x);
                        break;
                }
            }

            return new Ref(result);
        }
    }
}
