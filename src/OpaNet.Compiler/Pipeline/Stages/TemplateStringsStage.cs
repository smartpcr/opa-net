// -----------------------------------------------------------------------
// <copyright file="TemplateStringsStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (templateStringRewriter, Compiler.rewriteTemplateStrings,
// supportsTemplateStrings, containsTemplateString, rewriteTemplateStrings, rewriteTemplateStringTerm,
// rewriteTemplateString, isRefToKnownDefinedRule, queryCompiler.rewriteTemplateStrings) at commit 7c0ba9d
// (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>RewriteTemplateStrings</c>: every template string <c>$"a{x}b{f(y)}"</c> becomes a call
/// <c>internal.template_string(["a", {x}, "b", {__localN__ | __localN__ = f(y)}])</c>. Vars and refs to rules that
/// always have one value are wrapped in a set; any other interpolation is captured by a set comprehension, so an
/// undefined value renders instead of making the whole string undefined.
/// </summary>
internal static class TemplateStringsStage
{
    public const string InternalTemplateString = "internal.template_string";

    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.RewriteTemplateStrings, context =>
    {
        var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
        var modified = false;
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            if (!Contains(module))
            {
                continue;
            }

            var rw = new Rewriter(gen, context, Supports(context.Capabilities, module.RegoVersion));
            var rules = module.Rules.Select(rw.RuleChain).ToList();
            context.Error([.. rw.Errors]);
            modified |= rw.Modified;
            context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
        }

        if (modified)
        {
            context.RequiredBuiltins.Add(InternalTemplateString);
        }
    });

    /// <summary>compile.go supportsTemplateStrings.</summary>
    public static bool Supports(Capabilities capabilities, RegoVersion version) =>
        capabilities.HasFeatureAt(CapabilityFeatures.TemplateStrings, version) && capabilities.Catalog.Contains(InternalTemplateString);

    /// <summary>compile.go queryCompiler.rewriteTemplateStrings: the query body is the root scope.</summary>
    public static (Body Body, List<Diagnostic> Errors) RewriteQuery(Body body, LocalVarGenerator gen, CompilerContext context)
    {
        // Upstream checks support at the compiler's default version, which is v1.
        var rw = new Rewriter(gen, context, Supports(context.Capabilities, RegoVersion.V1));
        var (rewritten, _) = rw.RewriteBody(SafetyStages.ReservedVars(), body);
        return (rw.Errors.Count > 0 ? body : rewritten, rw.Errors);
    }

    // compile.go containsTemplateString.
    private static bool Contains(object node)
    {
        var found = false;
        new AstVisitor(x => found = found || x is TemplateString).Walk(node);
        return found;
    }

    private static VarSet Copy(VarSet set)
    {
        var copy = new VarSet();
        copy.Update(set);
        return copy;
    }

    private sealed class Rewriter(LocalVarGenerator gen, CompilerContext context, bool supported)
    {
        public List<Diagnostic> Errors { get; } = [];

        public bool Modified { get; private set; }

        // WalkRules visits each rule of an else chain on its own.
        public Rule RuleChain(Rule rule)
        {
            var @else = rule.Else is null ? null : this.RuleChain(rule.Else);
            if (!Contains(rule))
            {
                return @else == rule.Else ? rule : ResolveRefsStage.CopyRule(rule, rule.Head, rule.Body, @else);
            }

            var globals = VarVisitor.Collect(new ArrayValue([.. rule.Head.Args]));
            globals.Update(SafetyStages.ReservedVars());
            var (body, safe) = this.RewriteBody(globals, rule.Body);

            // The head sees the args, the reserved vars and everything the body binds.
            var scope = new Scope(this, safe);
            var h = rule.Head;
            var head = AstCopy.Head(
                h,
                args: [.. h.Args.Select(scope.Term)],
                key: h.Key is null ? null : scope.Term(h.Key),
                value: h.Value is null ? null : scope.Term(h.Value));
            return ResolveRefsStage.CopyRule(rule, head, body, @else);
        }

        // rewriteTemplateStrings over a body: every output var of the body is safe within it.
        public (Body Body, VarSet Safe) RewriteBody(VarSet globals, Body body)
        {
            var safe = SafetyStages.OutputVarsForBody(body.Exprs, context.GetArity, globals);
            safe.Update(globals);
            return (new Scope(this, safe).Body(body), safe);
        }

        // rewriteTemplateStringTerm: only a term that is itself a template string is rewritten.
        public Term RewriteTerm(VarSet safe, Term t)
        {
            if (t.Value is not TemplateString ts)
            {
                return t;
            }

            var call = this.Lower(safe, t.Location, ts);
            if (call is null)
            {
                return t;
            }

            this.Modified = true;
            return AstCopy.Value(t, call);
        }

        // rewriteTemplateString.
        private Call? Lower(VarSet safe, Location? loc, TemplateString ts)
        {
            if (!supported)
            {
                this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, "template-strings are not supported", loc));
                return null;
            }

            var errors = new List<Diagnostic>();
            var terms = new List<Term>();
            if (ts.Parts.Count == 0)
            {
                terms.Add(new Term(new StringValue(string.Empty)) { Location = loc });
            }

            foreach (var part in ts.Parts)
            {
                if (part is Term literal)
                {
                    terms.Add(literal);
                    continue;
                }

                var p = (Expr)part;
                Term t;
                if (p.Terms is CallTerms ct)
                {
                    if (ct.Terms[0].Value is Ref op && context.Capabilities.Catalog.TryGet(RegoText.Format(op), out var bi) && bi.Relation)
                    {
                        // Upstream reports this at the location of a not-yet-assigned term, i.e. none.
                        errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"illegal call to relation built-in '{bi.Name}' that may cause multiple outputs", null));
                        continue;
                    }

                    t = new Term(new Call(ct.Terms));
                }
                else if (p.Terms is Term term)
                {
                    t = term;
                }
                else
                {
                    errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"unexpected template-string expression type: *ast.{p.Terms.GetType().Name}", p.Location));
                    continue;
                }

                if ((t.Value is Ref r && this.IsRefToKnownDefinedRule(r)) || t.Value is Var)
                {
                    terms.Add(new Term(new SetValue([t])));
                    continue;
                }

                foreach (var v in VarVisitor.Collect(t, VarVisitorParams.Safety).Diff(safe).Sorted())
                {
                    errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"var {context.RewrittenVars.GetValueOrDefault(v, v)} is undeclared", t.Location));
                }

                var x = AstCopy.VarTerm(gen.Generate(), t.Location);
                var capture = new Expr
                {
                    Terms = new CallTerms([AstCopy.OperatorTerm("eq", null), x, t]),
                    With = p.With,
                    Location = t.Location,
                };
                terms.Add(new Term(new SetComprehension(x, new Body([capture]))) { Location = t.Location });
            }

            if (errors.Count > 0)
            {
                this.Errors.AddRange(errors);
                return null;
            }

            var opTerm = new Term(new Ref([AstCopy.VarTerm("internal", null), new Term(new StringValue("template_string"))]));
            return new Call([opTerm, new Term(new ArrayValue(terms))]);
        }

        // compile.go isRefToKnownDefinedRule: the ref always has exactly one value.
        private bool IsRefToKnownDefinedRule(Ref r)
        {
            if (r.Terms.Count < 2 || r.Terms[0].Value is not Var { Name: "data" } || context.RuleTree?.Find(r.Terms) is not { Values.Count: > 0 } node)
            {
                return false;
            }

            var first = node.Values[0];
            if (first.Head.Args.Count > 0)
            {
                return false;
            }

            if (first.Default || first.Head.Kind == RuleKind.MultiValue)
            {
                return true;
            }

            return node.Values.Count == 1 ? ResolveRefsStage.IsConstantRule(first) : node.Values.Skip(1).Any(x => x.Default);
        }
    }

    /// <summary>The generic walk of rewriteTemplateStrings with one fixed safe set; closures recurse with their own.</summary>
    private sealed class Scope(Rewriter owner, VarSet safe) : AstRebuilder
    {
        public override Expr Expr(Expr e)
        {
            if (e.Terms is Every ev)
            {
                var domain = owner.RewriteTerm(safe, ev.Domain);
                var s = Copy(safe);
                s.Update(VarVisitor.Collect(new ArrayValue(ev.Key is null ? [ev.Value] : [ev.Key, ev.Value])));
                var (body, _) = owner.RewriteBody(s, ev.Body);
                e = AstCopy.Expr(e, new Every { Key = ev.Key, Value = ev.Value, Domain = domain, Body = body, Location = ev.Location });
            }

            return base.Expr(e);
        }

        // Upstream keeps walking into what it rewrote, so nested template strings and closures are handled too.
        public override Term Term(Term t)
        {
            switch (t.Value)
            {
                case TemplateString:
                    t = owner.RewriteTerm(safe, t);
                    break;
                case ArrayComprehension ac:
                {
                    var (body, s) = owner.RewriteBody(safe, ac.Body);
                    t = AstCopy.Value(t, new ArrayComprehension(owner.RewriteTerm(s, ac.Term), body));
                    break;
                }

                case SetComprehension sc:
                {
                    var (body, s) = owner.RewriteBody(safe, sc.Body);
                    t = AstCopy.Value(t, new SetComprehension(owner.RewriteTerm(s, sc.Term), body));
                    break;
                }

                case ObjectComprehension oc:
                {
                    var (body, s) = owner.RewriteBody(safe, oc.Body);
                    t = AstCopy.Value(t, new ObjectComprehension(owner.RewriteTerm(s, oc.Key), owner.RewriteTerm(s, oc.Value), body));
                    break;
                }
            }

            return base.Term(t);
        }
    }
}
