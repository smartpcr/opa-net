// -----------------------------------------------------------------------
// <copyright file="PrintCallsStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (Compiler.rewritePrintCalls, rewritePrintCalls,
// erasePrintCalls, erasePrintCallsInBody, isPrintCall) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>RewritePrintCalls</c>. With print statements disabled (upstream's default) every <c>print(...)</c> expression
/// is erased; otherwise each becomes <c>internal.print([{__localN__ | __localN__ = arg}, ...])</c> so undefined
/// operands do not short-circuit, after checking each operand only closes over vars already safe.
/// </summary>
internal static class PrintCallsStage
{
    public const string InternalPrint = "internal.print";

    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.RewritePrintCalls, context =>
    {
        var modified = false;
        if (!context.EnablePrintStatements)
        {
            var eraser = new Eraser();
            foreach (var name in context.SortedNames)
            {
                var module = context.Modules[name];
                eraser.Modified = false;
                var rules = module.Rules.Select(eraser.Rule).ToList();
                if (eraser.Modified)
                {
                    modified = true;
                    context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
                }
            }
        }
        else
        {
            var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
            foreach (var name in context.SortedNames)
            {
                var module = context.Modules[name];
                var rewriter = new Rewriter(gen, context.GetArity, context.RewrittenVars);
                var rules = new List<Rule>();
                foreach (var rule in module.Rules)
                {
                    rules.Add(rewriter.RuleChain(rule));
                    if (rewriter.Errors.Count > 0)
                    {
                        context.Error([.. rewriter.Errors]);
                        rewriter.Errors.Clear();
                    }
                }

                modified |= rewriter.Modified;
                context.SetModule(name, ResolveRefsStage.CopyModule(module, rules));
            }
        }

        if (modified)
        {
            context.RequiredBuiltins.Add("print");
        }
    });

    /// <summary>compile.go isPrintCall.</summary>
    public static bool IsPrintCall(Expr e) => AstCopy.IsGlobalCall(e, "print");

    /// <summary>compile.go erasePrintCallsInBody over a query body.</summary>
    public static Body Erase(Body body) => new Eraser().Body(body);

    /// <summary>compile.go erasePrintCalls: drops print expressions; an emptied body becomes <c>true</c>.</summary>
    internal sealed class Eraser : AstRebuilder
    {
        public bool Modified { get; set; }

        public override Body Body(Body body)
        {
            var exprs = base.Body(body).Exprs;
            if (!exprs.Any(IsPrintCall))
            {
                return new Body(exprs);
            }

            this.Modified = true;
            var kept = exprs.Where(e => !IsPrintCall(e)).ToList();
            if (kept.Count == 0)
            {
                var loc = body.Exprs.Count > 0 ? body.Exprs[0].Location : null;
                kept.Add(new Expr { Terms = new Term(new BooleanValue(true)) { Location = loc }, Location = loc });
            }

            return AstCopy.Body(kept);
        }
    }

    /// <summary>compile.go rewritePrintCalls with the per-rule globals of Compiler.rewritePrintCalls.</summary>
    internal sealed class Rewriter(LocalVarGenerator gen, Func<Ref, int> arity, IReadOnlyDictionary<string, string> rewritten)
    {
        public List<Diagnostic> Errors { get; } = [];

        public bool Modified { get; private set; }

        public Rule RuleChain(Rule rule)
        {
            var globals = SafetyStages.ReservedVars();
            globals.Update(VarVisitor.Collect(new ArrayValue([.. rule.Head.Args]), new VarVisitorParams { SkipWildcardVars = true }));

            // WalkBodies over the head first: head comprehension bodies only see the args.
            var headXform = new ClosureBodies(b => this.RewriteBody(b, globals));
            var h = rule.Head;
            var head = this.Errors.Count > 0 ? h : AstCopy.Head(
                h,
                key: h.Key is null ? null : headXform.Term(h.Key),
                value: h.Value is null ? null : headXform.Term(h.Value));
            var body = this.Errors.Count > 0 ? rule.Body : this.RewriteBody(rule.Body, globals);
            var @else = rule.Else is null ? null : this.RuleChain(rule.Else);
            return ResolveRefsStage.CopyRule(rule, head, body, @else);
        }

        public Body RewriteBody(Body body, VarSet globals)
        {
            var exprs = body.Exprs.ToList();
            for (var i = 0; i < exprs.Count; i++)
            {
                if (!ContainsNestedBody(exprs[i]))
                {
                    continue;
                }

                var safe = SafetyStages.OutputVarsForBody(exprs.Take(i), arity, globals);
                safe.Update(globals);
                var nested = new ClosureBodies(b => this.RewriteBody(b, safe), safe);
                exprs[i] = nested.Expr(exprs[i]);
                if (this.Errors.Count > 0)
                {
                    return body;
                }
            }

            for (var i = 0; i < exprs.Count; i++)
            {
                if (!IsPrintCall(exprs[i]))
                {
                    continue;
                }

                this.Modified = true;
                var safe = SafetyStages.OutputVarsForBody(exprs.Take(i), arity, globals);
                safe.Update(globals);
                foreach (var prior in exprs.Take(i))
                {
                    AstVisitor.WalkVars(prior, v =>
                    {
                        if (SafetyStages.IsGenerated(v.Name))
                        {
                            safe.Add(v.Name);
                        }
                    });
                }

                var args = ((CallTerms)exprs[i].Terms).Terms.Skip(1).ToList();
                foreach (var arg in args)
                {
                    foreach (var v in VarVisitor.Collect(arg, VarVisitorParams.Safety).Diff(safe).Sorted())
                    {
                        this.Errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"var {rewritten.GetValueOrDefault(v, v)} is undeclared", arg.Location));
                    }
                }

                if (this.Errors.Count > 0)
                {
                    return body;
                }

                var loc = exprs[i].Location;
                var captures = args.Select(arg =>
                {
                    var x = AstCopy.VarTerm(gen.Generate(), arg.Location);
                    var capture = new Expr { Terms = new CallTerms([AstCopy.OperatorTerm("eq", null), x, arg]), Location = arg.Location };
                    return new Term(new SetComprehension(x, new Body([capture]))) { Location = arg.Location };
                }).ToList();
                var op = new Term(new Ref([AstCopy.VarTerm("internal"), new Term(new StringValue("print"))])) { Location = loc };
                exprs[i] = new Expr { Index = i, Terms = new CallTerms([op, new Term(new ArrayValue(captures)) { Location = loc }]), Location = loc };
            }

            return AstCopy.Body(exprs);
        }

        // compile.go containsNestedBody (WalkClosures plus not/and/or).
        private static bool ContainsNestedBody(Expr e)
        {
            var found = e.Terms is Every or Not or LogicalAnd or LogicalOr;
            new AstVisitor(x => found = found || x is ArrayComprehension or SetComprehension or ObjectComprehension).Walk(e);
            return found;
        }
    }

    /// <summary>WalkClosures: applies <c>f</c> to the outermost closure bodies only; <c>every</c> extends the safe set first.</summary>
    private sealed class ClosureBodies(Func<Body, Body> f, VarSet? safe = null) : AstRebuilder
    {
        public override Body Body(Body body) => f(body);

        public override Expr Expr(Expr e)
        {
            if (e.Terms is Every ev && safe is not null)
            {
                var kv = VarVisitor.Collect(new ArrayValue(ev.Key is null ? [ev.Value] : [ev.Key, ev.Value]));
                safe.Update(kv);
            }

            return base.Expr(e);
        }
    }
}
