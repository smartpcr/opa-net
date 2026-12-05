// -----------------------------------------------------------------------
// <copyright file="IndexingStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (buildRuleIndices, buildComprehensionIndices,
// getComprehensionIndex and its regression and nested-candidate visitors) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Indexing;

/// <summary>
/// <c>BuildRuleIndices</c>: attaches a <see cref="RuleIndex"/> to every rule-tree node holding rules.
/// <c>BuildComprehensionIndices</c>: finds the comprehensions evaluation can cache, keyed by outer vars.
/// </summary>
internal static class IndexingStages
{
    // compile.go comprehensionIndexDenylist: the operand of these calls whose outer vars make indexing a regression.
    private static readonly Dictionary<string, int> ComprehensionIndexDenylist = new(StringComparer.Ordinal) { ["walk"] = 1 };

    public static ICompilerStage BuildComprehensionIndices { get; } = new CompilerStage(StageNames.BuildComprehensionIndices, context =>
    {
        foreach (var module in context.SortedModules)
        {
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    var candidates = SafetyStages.ReservedVars();
                    new VarVisitor(new VarVisitorParams { SkipWildcardVars = true }, candidates).WalkTerms(r.Head.Args);
                    Build(context.GetArity, candidates, r.Body, context.ComprehensionIndices);
                }
            }
        }
    });
    public static ICompilerStage BuildRuleIndices { get; } = new CompilerStage(StageNames.BuildRuleIndices, context =>
    {
        var tree = context.RuleTree;
        if (tree is null)
        {
            return;
        }

        tree.DepthFirst(node =>
        {
            if (node.Values.Count == 0)
            {
                return false;
            }

            var rules = node.Values.ToList();
            var hasNonGroundRef = rules.Any(r => !RefIndices.IsGroundRef(context.RuleRef(r)));

            // All rules within the extent of a rule with a general ref are indexed together: `b.c[x].e := 1`,
            // `b.c.d := 2` and `b.c.d2.e[x] := 3` all go on the index at data.a.b.c.
            if (hasNonGroundRef)
            {
                rules.Clear();
                node.DepthFirst(c =>
                {
                    rules.AddRange(c.Values);
                    return false;
                });
            }

            var index = new RuleIndex(tree.IsVirtual);
            if (index.Build(rules))
            {
                node.Index = index;
            }

            return hasNonGroundRef;
        });
    });

    // compile.go buildComprehensionIndices: every body, nested ones included; vars of the expressions before a
    // comprehension are candidates for its keys.
    private static void Build(Func<Ref, int> arity, VarSet candidates, Body body, Dictionary<Term, ComprehensionIndex> result)
    {
        var cpy = candidates.Copy();
        new AstVisitor(x =>
        {
            if (x is Body b)
            {
                foreach (var expr in b.Exprs)
                {
                    if (GetComprehensionIndex(arity, cpy, expr) is { } index)
                    {
                        result[index.Term] = index;
                    }

                    new VarVisitor(new VarVisitorParams { SkipClosures = true, SkipRefCallHead = true }, cpy).Walk(expr);
                }
            }

            return false;
        }).Walk(body);
    }

    // compile.go getComprehensionIndex: `x = <comprehension>` whose body is safe on its own, indexed on the
    // candidates its body outputs.
    private static ComprehensionIndex? GetComprehensionIndex(Func<Ref, int> arity, VarSet candidates, Expr expr)
    {
        if (!AstCopy.IsEquality(expr) || expr.Negated || expr.With.Count > 0)
        {
            return null;
        }

        var (lhs, rhs) = (AstCopy.Operand(expr, 0), AstCopy.Operand(expr, 1));
        var term = lhs?.Value is Var && IsComprehension(rhs?.Value) ? rhs
            : rhs?.Value is Var && IsComprehension(lhs?.Value) ? lhs
            : null;
        if (term is null)
        {
            return null;
        }

        var body = term.Value switch
        {
            ArrayComprehension a => a.Body,
            SetComprehension s => s.Body,
            ObjectComprehension o => o.Body,
            _ => throw new InvalidOperationException("unreachable"),
        };

        // A body closing over outer vars it does not output cannot be evaluated without the outer bindings.
        var reserved = SafetyStages.ReservedVars();
        var outputs = SafetyStages.OutputVarsForBody(body.Exprs, arity, reserved);
        var unsafeVars = VarVisitor.Collect(body, VarVisitorParams.Safety).Diff(outputs);
        if (unsafeVars.DiffCount(reserved) > 0 || IsRegression(candidates, body) || HasNestedCandidate(candidates, body))
        {
            return null;
        }

        var keys = candidates.Intersect(outputs).Sorted();
        return keys.Count == 0 ? null : new ComprehensionIndex(term, [.. keys.Select(k => new Term(new Var(k)))]);
    }

    private static bool IsComprehension(AstValue? v) => v is ArrayComprehension or SetComprehension or ObjectComprehension;

    // compile.go comprehensionIndexRegressionCheckVisitor: a candidate a ref iterates over (or walk() reads)
    // before the body binds it makes the indexed comprehension slower than the plain one.
    private static bool IsRegression(VarSet candidates, Body body)
    {
        var seen = new VarSet();
        var worse = false;
        void Assert(VarSet vs) => worse |= vs.Any(v => candidates.Contains(v) && !seen.Contains(v));

        var vis = new AstVisitor(x =>
        {
            if (!worse)
            {
                switch (x)
                {
                    case Expr { Terms: CallTerms ct } when ComprehensionIndexDenylist.TryGetValue(RegoText.Format(ct.Terms[0].Value), out var pos)
                        && pos + 1 < ct.Terms.Count:
                        Assert(VarVisitor.Collect(ct.Terms[pos + 1]));
                        break;
                    case Ref r:
                        var outputs = new VarVisitor(new VarVisitorParams { SkipRefHead = true });
                        outputs.WalkRef(r);
                        Assert(outputs.Vars);
                        break;
                    case Var v:
                        seen.Add(v.Name);
                        break;
                    case ArrayComprehension or SetComprehension or ObjectComprehension:
                        return true;
                }
            }

            return worse;
        });
        foreach (var expr in body.Exprs)
        {
            vis.Walk(expr);
        }

        return worse;
    }

    // compile.go comprehensionIndexNestedCandidateVisitor: the evaluator cannot cache a comprehension whose nested
    // comprehensions close over the candidates.
    private static bool HasNestedCandidate(VarSet candidates, Body body)
    {
        var found = false;
        var vis = new AstVisitor(x =>
        {
            if (found)
            {
                return true;
            }

            if (x is AstValue v && IsComprehension(v))
            {
                found = VarVisitor.Collect(v, new VarVisitorParams { SkipRefHead = true }).Any(candidates.Contains);
                return true;
            }

            return false;
        });
        foreach (var expr in body.Exprs)
        {
            vis.Walk(expr);
        }

        return found;
    }
}
