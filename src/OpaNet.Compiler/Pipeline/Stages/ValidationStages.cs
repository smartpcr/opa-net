// -----------------------------------------------------------------------
// <copyright file="ValidationStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (checkRuleConflicts, flattenMatchingChildren,
// mixedKindsOverlap, refsOverlap, formatConflict, ModuleTreeNode.find, ruleRefSet.AddPrefix, checkUndefinedFuncs,
// arityMismatchError, checkVoidCalls) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using System.Globalization;
using OpaNet.Rego.Ast;

/// <summary>The <c>CheckRuleConflicts</c>, <c>CheckUndefinedFuncs</c> and <c>CheckVoidCalls</c> stages.</summary>
internal static class ValidationStages
{
    /// <summary><c>CheckRuleConflicts</c>: rules of mixed kinds, arities or extents at one path; packages shadowing rules.</summary>
    public static ICompilerStage CheckRuleConflicts { get; } = new CompilerStage(StageNames.CheckRuleConflicts, RuleConflicts);

    /// <summary><c>CheckUndefinedFuncs</c>: calls to unknown functions or with the wrong number of operands.</summary>
    public static ICompilerStage CheckUndefinedFuncs { get; } = new CompilerStage(StageNames.CheckUndefinedFuncs, context =>
    {
        foreach (var module in context.SortedModules)
        {
            context.Error([.. UndefinedFuncs(module, context.GetArity, context.RewrittenVars, r => context.Capabilities.Catalog.Contains(RegoText.Format(r)))]);
        }
    });

    /// <summary><c>CheckVoidCalls</c>: calls to functions without a result (e.g. <c>print</c>) used as values.</summary>
    public static ICompilerStage CheckVoidCalls { get; } = new CompilerStage(StageNames.CheckVoidCalls, context =>
    {
        foreach (var module in context.SortedModules)
        {
            context.Error([.. VoidCalls(module, context.Capabilities.Catalog)]);
        }
    });

    /// <summary>location.go Location.String.</summary>
    public static string FormatLocation(Location? loc) =>
        loc is null ? "<nil>"
        : loc.File.Length > 0 ? $"{loc.File}:{loc.Row}"
        : loc.Text.Length > 0 ? loc.Text
        : $"{loc.Row}:{loc.Col}";

    /// <summary>compile.go checkUndefinedFuncs.</summary>
    /// <param name="node">The module, rule or body to check.</param>
    /// <param name="arity">compile.go GetArity.</param>
    /// <param name="rewritten">Generated vars mapped back to source vars, for messages.</param>
    /// <param name="typed">Whether the type environment knows the function (builtin errors are terser).</param>
    public static List<Diagnostic> UndefinedFuncs(object node, Func<Ref, int> arity, IReadOnlyDictionary<string, string> rewritten, Func<Ref, bool> typed)
    {
        var errs = new List<Diagnostic>();
        new AstVisitor(x =>
        {
            if (x is not Expr { Terms: CallTerms ct } expr || ct.Terms[0].Value is not Ref op)
            {
                return false;
            }

            var operands = ct.Terms.Count - 1;
            var n = arity(op);
            if (n >= 0)
            {
                var actual = expr.Generated ? operands - 1 : operands;
                var bad = expr.Generated ? !AstCopy.IsEquality(expr) && operands != n + 1 : operands != n && operands != n + 1;
                if (!bad)
                {
                    return false;
                }

                var name = RegoText.Format(Rewrite(op, rewritten));
                var msg = typed(op) ? $"{name}: arity mismatch"
                    : string.Create(CultureInfo.InvariantCulture, $"function {name} has arity {n}, got {actual} argument{(actual != 1 ? "s" : string.Empty)}");
                errs.Add(Diagnostic.Error(DiagnosticCodes.TypeError, msg, expr.Location));
                return true;
            }

            errs.Add(Diagnostic.Error(DiagnosticCodes.TypeError, $"undefined function {RegoText.Format(Rewrite(op, rewritten))}", expr.Location));
            return true;
        }).Walk(node);
        return errs;
    }

    /// <summary>compile.go checkVoidCalls.</summary>
    public static List<Diagnostic> VoidCalls(object node, BuiltinCatalog catalog)
    {
        var errs = new List<Diagnostic>();
        new AstVisitor(x =>
        {
            if (x is Term { Value: Call call } t && call.Terms[0].Value is Ref op
                && catalog.TryGet(RegoText.Format(op), out var bi) && bi.Decl.Result is null)
            {
                errs.Add(Diagnostic.Error(DiagnosticCodes.TypeError, $"{RegoText.Format(call)} used as value", t.Location));
            }

            return false;
        }).Walk(node);
        return errs;
    }

    // compile.go rewriteVarsInRef.
    private static Ref Rewrite(Ref r, IReadOnlyDictionary<string, string> rewritten) =>
        (Ref)AstCopy.MapVars(r, v => rewritten.GetValueOrDefault(v));

    // term.go Ref.IsGround: the head is not considered.
    private static bool IsGroundRef(Ref r) => r.Terms.Skip(1).All(t => RegoText.IsGround(t.Value));

    private static bool IsSingleValue(Rule r) => r.Head.Value is not null;

    private static void RuleConflicts(CompilerContext context)
    {
        var rw = context.RewrittenVars;
        context.RuleTree?.DepthFirst(node =>
        {
            var rules = node.Values;
            if (rules.Count == 0)
            {
                return false;
            }

            var kinds = new HashSet<bool>();
            var arities = new HashSet<int>();
            int complete = 0, partial = 0;
            bool multiSet = false, multiObject = false;
            var name = string.Empty;
            List<(Ref Ref, Location? Loc)>? conflicts = null;
            var defaults = new List<Rule>();
            foreach (var r in rules)
            {
                var reference = context.RuleRef(r);
                name = RegoText.Format(Rewrite(reference, rw));
                kinds.Add(IsSingleValue(r));
                arities.Add(r.Head.Args.Count);
                if (r.Default)
                {
                    defaults.Add(r);
                }

                if (IsGroundRef(reference) && node.Children.Count > 0)
                {
                    conflicts = FlattenChildren(context, node, _ => true);
                }

                if (IsSingleValue(r) && IsGroundRef(r.Head.Reference))
                {
                    complete++;
                }
                else
                {
                    partial++;
                }

                if (!IsSingleValue(r))
                {
                    multiSet |= IsGroundRef(reference);
                    multiObject |= !IsGroundRef(reference);
                }
            }

            if (conflicts is null && node.Children.Count > 0 && rules.FirstOrDefault(r => !IsGroundRef(context.RuleRef(r))) is not null)
            {
                var funcs = FlattenChildren(context, node, r => r.Head.Args.Count > 0);
                if (funcs.Count > 0)
                {
                    conflicts = funcs;
                }
            }

            if (conflicts is not null)
            {
                var lines = conflicts.Select(c => $"\n  rule {RegoText.Format(Rewrite(c.Ref, rw))} at {FormatLocation(c.Loc)}");
                return !context.Error(Diagnostic.Error(DiagnosticCodes.TypeError, $"rule {name} conflicts with:{string.Concat(lines)}", rules[0].Location));
            }

            if ((kinds.Count > 1 && MixedKindsOverlap(context, rules)) || arities.Count > 1 || (complete >= 1 && partial >= 1) || (multiSet && multiObject))
            {
                return !context.Error(Diagnostic.Error(DiagnosticCodes.TypeError, $"conflicting rules {name} found", rules[0].Location));
            }

            if (defaults.Count > 1)
            {
                var at = string.Join(", ", defaults.Select(d => FormatLocation(d.Location)));
                return !context.Error(Diagnostic.Error(DiagnosticCodes.TypeError, $"multiple default rules {name} found at {at}", context.ModuleOf(defaults[0]).Package.Location));
            }

            return false;
        });

        context.ModuleTree?.DepthFirst(node =>
        {
            foreach (var module in node.Modules)
            {
                foreach (var rule in module.Rules)
                {
                    var reference = RegoText.GroundPrefix(rule.Head.Reference);
                    if (reference.Terms.Count < rule.Head.Reference.Terms.Count || Find(node, reference) is not { } child)
                    {
                        continue;
                    }

                    foreach (var childModule in child.Modules.Where(m => !ReferenceEquals(m, module)))
                    {
                        var msg = $"{FormatPackage(childModule.Package)} conflicts with rule {RegoText.Format(rule.Head.Reference)} defined at {FormatLocation(rule.Location)}";
                        if (!context.Error(Diagnostic.Error(DiagnosticCodes.TypeError, msg, module.Package.Location)))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        });
    }

    // compile.go flattenMatchingChildren with ruleRefSet.AddPrefix: the shortest matching refs, sorted.
    private static List<(Ref Ref, Location? Loc)> FlattenChildren(CompilerContext context, RuleTreeNode node, Func<Rule, bool> match)
    {
        var set = new List<(Ref Ref, Location? Loc)>();
        foreach (var sub in node.Children.Values)
        {
            sub.DepthFirst(x =>
            {
                foreach (var rule in x.Values.Where(match))
                {
                    var r = context.RuleRef(rule);
                    if (set.Any(s => RegoText.HasPrefix(r, s.Ref)))
                    {
                        continue;
                    }

                    set.RemoveAll(s => RegoText.HasPrefix(s.Ref, r));
                    set.Insert(0, (r, rule.Location));
                }

                return false;
            });
        }

        set.Sort((a, b) => AstComparer.Compare(a.Ref, b.Ref));
        return set;
    }

    private static bool MixedKindsOverlap(CompilerContext context, List<Rule> rules)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            for (var j = i + 1; j < rules.Count; j++)
            {
                if (IsSingleValue(rules[i]) != IsSingleValue(rules[j]) && RefsOverlap(context.RuleRef(rules[i]), context.RuleRef(rules[j])))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool RefsOverlap(Ref a, Ref b)
    {
        for (var i = 0; i < Math.Min(a.Terms.Count, b.Terms.Count); i++)
        {
            if (RegoText.IsGround(a.Terms[i].Value) && RegoText.IsGround(b.Terms[i].Value) && !RegoText.Equal(a.Terms[i].Value, b.Terms[i].Value))
            {
                return false;
            }
        }

        return true;
    }

    // compile.go ModuleTreeNode.find, returning the node only when the whole ref matched (empty tail).
    private static ModuleTreeNode? Find(ModuleTreeNode node, Ref reference)
    {
        foreach (var (term, i) in reference.Terms.Select((t, i) => (t, i)))
        {
            var key = i == 0 && term.Value is Var v ? new StringValue(v.Name) : term.Value;
            if (!node.Children.TryGetValue(key, out var next))
            {
                return null;
            }

            node = next;
        }

        return node;
    }

    // policy.go Package.String.
    private static string FormatPackage(Package pkg)
    {
        var path = pkg.Path.Terms;
        var first = path[1].Value is StringValue s ? new Term(new Var(s.Value)) : path[1];
        return "package " + RegoText.Format(new Ref([first, .. path.Skip(2)]));
    }
}
