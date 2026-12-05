// -----------------------------------------------------------------------
// <copyright file="ModuleStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (checkKeywordOverrides, checkImports, removeImports,
// setModuleTree, setRuleTree, setGraph, checkRecursion, checkSelfPath, dynamicCause, causeConditions, originNote,
// uncheckedCondition, builtinMayReturn) and v1/ast/rego_v1.go (checkDuplicateImports, checkRootDocumentOverrides) at
// commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;

/// <summary>The module-tree stages of compile.go and the checks they run.</summary>
internal static class ModuleStages
{
    private static readonly HashSet<string> ReservedVars = new(StringComparer.Ordinal) { "data", "input" };

    /// <summary><c>CheckKeywordOverrides</c>: rules, args and assigned vars must not shadow <c>data</c> or <c>input</c>.</summary>
    public static ICompilerStage CheckKeywordOverrides { get; } = new CompilerStage(StageNames.CheckKeywordOverrides, context =>
    {
        // Every module this engine compiles is Rego v1-compatible (v1 or v2), so the check always applies.
        foreach (var module in context.SortedModules)
        {
            if (!context.ErrorRecoverable([.. CheckRootDocumentOverrides(module)]))
            {
                continue;
            }
        }
    });

    /// <summary><c>CheckDuplicateImports</c> (compile.go checkImports).</summary>
    public static ICompilerStage CheckDuplicateImports { get; } = new CompilerStage(StageNames.CheckDuplicateImports, context =>
    {
        var caps = context.Capabilities;
        var v1Import = caps.HasFeature("rego_v1_import") || caps.HasFeature(CapabilityFeatures.RegoV1) || caps.HasFeature(CapabilityFeatures.RegoV2);
        var v2Import = caps.HasFeature(CapabilityFeatures.RegoV2Import) || caps.HasFeature(CapabilityFeatures.RegoV2);
        foreach (var module in context.SortedModules)
        {
            foreach (var import in module.Imports)
            {
                if (!v1Import && IsRegoImport(import, "v1"))
                {
                    context.ErrorRecoverable(Diagnostic.Error(DiagnosticCodes.CompileError, "rego.v1 import is not supported", import.Location));
                }

                if (!v2Import && IsRegoImport(import, "v2"))
                {
                    context.ErrorRecoverable(Diagnostic.Error(DiagnosticCodes.CompileError, "rego.v2 import is not supported", import.Location));
                }
            }
        }

        var errors = new List<Diagnostic>();
        foreach (var module in context.SortedModules)
        {
            var processed = new Dictionary<string, Import>(StringComparer.Ordinal);
            foreach (var import in module.Imports)
            {
                var name = ResolveRefsStage.ImportName(import);
                if (processed.TryGetValue(name, out var first))
                {
                    errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"import must not shadow {FormatImport(first)}", import.Location));
                }
                else
                {
                    processed[name] = import;
                }
            }
        }

        context.ErrorRecoverable([.. errors]);
    });

    /// <summary><c>RemoveImports</c>: moves each module's imports aside; refs are already resolved.</summary>
    public static ICompilerStage RemoveImports { get; } = new CompilerStage(StageNames.RemoveImports, context =>
    {
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            context.Imports[name] = module.Imports;
            context.SetModule(name, ResolveRefsStage.CopyModule(module, module.Rules, []));
        }
    });

    /// <summary><c>SetModuleTree</c>.</summary>
    public static ICompilerStage SetModuleTree { get; } = new CompilerStage(StageNames.SetModuleTree, context =>
        context.ModuleTree = ModuleTreeNode.Build(context.Modules));

    /// <summary><c>SetRuleTree</c>.</summary>
    public static ICompilerStage SetRuleTree { get; } = new CompilerStage(StageNames.SetRuleTree, context =>
        context.RuleTree = RuleTreeNode.Build(context.ModuleTree ?? ModuleTreeNode.Build(context.Modules), context.RuleRef));

    // The modules and rule tree each SetGraph run saw, by compilation.
    private static readonly ConditionalWeakTable<CompilerContext, GraphWorld> GraphSnapshots = new();

    /// <summary><c>SetGraph</c>.</summary>
    public static ICompilerStage SetGraph { get; } = new CompilerStage(StageNames.SetGraph, context =>
    {
        var tree = context.RuleTree ?? RuleTreeNode.Build(context.ModuleTree ?? ModuleTreeNode.Build(context.Modules), context.RuleRef);
        context.Graph = RuleGraph.Build(context.SortedModules, r => RuleGraph.GetRulesDynamic(tree, r, context.RuleRef));

        // Upstream records the refs behind dynamic edges here, before later stages rewrite the rules (Graph.addDynamic),
        // whereas this graph is rebuilt over the rewritten modules. The modules are immutable, so keeping them is enough
        // to work those refs out as upstream saw them if a recursion error needs them.
        GraphSnapshots.AddOrUpdate(context, new GraphWorld([.. context.SortedNames.Select(n => (n, context.Modules[n]))], tree));
    });

    /// <summary><c>CheckRecursion</c>: no rule may depend on itself.</summary>
    public static ICompilerStage CheckRecursion { get; } = new CompilerStage(StageNames.CheckRecursion, context =>
    {
        var graph = context.Graph;
        if (graph is null || context.RuleTree is null || graph.Sort() is not null)
        {
            return;
        }

        var causes = new RecursionCauses(
            GraphSnapshots.TryGetValue(context, out var snapshot) ? snapshot : null,
            new GraphWorld([.. context.SortedNames.Select(n => (n, context.Modules[n]))], context.RuleTree));
        context.RuleTree.DepthFirst(node =>
        {
            foreach (var rule in node.Values)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    CheckSelfPath(context, graph, causes, r);
                }
            }

            return false;
        });
    });

    // compile.go checkSelfPath. A cycle through a ref's variable term is only reported as possible: the compiler cannot
    // tell whether the variable ever selects the rule that closes it.
    private static void CheckSelfPath(CompilerContext context, RuleGraph graph, RecursionCauses causes, Rule rule)
    {
        var path = graph.FindPath(rule, rule, staticOnly: false);
        if (path.Count == 0)
        {
            return;
        }

        var verb = "is";
        var cause = string.Empty;
        if (!graph.IsStatic(path))
        {
            // The search above may have found a dynamic cycle ahead of a static one.
            var staticPath = graph.FindPath(rule, rule, staticOnly: true);
            if (staticPath.Count > 0)
            {
                path = staticPath;
            }
            else
            {
                verb = "may be";
                cause = DynamicCause(context, graph, causes, path);
            }
        }

        var names = string.Join(" -> ", path.Select(r => RuleText(context, r)));
        context.Error(Diagnostic.Error(
            DiagnosticCodes.RecursionError,
            $"rule {RuleText(context, rule)} {verb} recursive: {names}{cause}",
            rule.Location));
    }

    // compile.go astNodeToString: the rule's ref with generated vars shown as written.
    private static string RuleText(CompilerContext context, Rule rule) => RegoText.Format(Rewrite(context, context.RuleRef(rule)));

    // compile.go rewriteVarsInRef(c.RewrittenVars), as ValidationStages.Rewrite does.
    private static Ref Rewrite(CompilerContext context, Ref reference) =>
        (Ref)AstCopy.MapVars(reference, v => context.RewrittenVars.GetValueOrDefault(v));

    // compile.go maxCauseConditions: how many term conditions a recursion error spells out. Past it, the error only
    // names the ref.
    private const int MaxCauseConditions = 2;

    // compile.go maxOriginMembers: how many values of a collection an error lists.
    private const int MaxOriginMembers = 5;

    // compile.go dynamicCause: describes the first dynamic edge on path, the ref that closes the cycle and, where
    // short enough, the values its terms need for that.
    private static string DynamicCause(CompilerContext context, RuleGraph graph, RecursionCauses causes, IReadOnlyList<Rule> path)
    {
        for (var i = 1; i < path.Count; i++)
        {
            if (graph.IsStatic([path[i - 1], path[i]]) || causes.CauseOf(path[i - 1], path[i]) is not { } edge)
            {
                continue;
            }

            // Past the target's length, the ref only reads from the rule's value.
            var target = path[i];
            var targetRef = context.RuleRef(target);
            var reference = Rewrite(context, new Ref([.. edge.Ref.Terms.Take(Math.Min(edge.Ref.Terms.Count, targetRef.Terms.Count))]));

            var b = new StringBuilder(" (");
            b.Append(RegoText.Format(reference));
            if (i > 1)
            {
                b.Append(" in ").Append(RuleText(context, path[i - 1]));
            }

            var positions = new List<int>();
            RefSelectsRule(edge.Sel, targetRef, edge.Bound, positions);
            var conds = CauseConditions(reference, targetRef, positions);

            if (conds is not { Count: > 0 and <= MaxCauseConditions } || UncheckedCondition(edge, conds) is not null)
            {
                b.Append(" could refer to ").Append(RuleText(context, target));
            }
            else
            {
                b.Append(" refers to ").Append(RuleText(context, target));
                for (var j = 0; j < conds.Count; j++)
                {
                    var cond = conds[j];
                    b.Append(j == 0 ? " if " : " and ")
                     .Append(RegoText.Format(cond.Term)).Append(" is ").Append(RegoText.Format(cond.Value));
                    if (OriginNote(context, edge, path[i - 1], cond) is { Length: > 0 } note)
                    {
                        b.Append(" (").Append(note).Append(')');
                    }
                }
            }

            return b.Append(')').ToString();
        }

        return string.Empty;
    }

    // compile.go causeConditions: pairs the terms of the ref at positions with the values ruleRef needs there, once
    // per term. A term needing two values can't select ruleRef, so there is no condition to give (null).
    private static List<CauseCondition>? CauseConditions(Ref reference, Ref ruleRef, List<int> positions)
    {
        var conds = new List<CauseCondition>(positions.Count);
        foreach (var pos in positions)
        {
            var i = conds.FindIndex(c => RegoText.Equal(c.Term.Value, reference.Terms[pos].Value));
            if (i < 0)
            {
                conds.Add(new CauseCondition(pos, reference.Terms[pos], ruleRef.Terms[pos]));
            }
            else if (!RegoText.Equal(conds[i].Value.Value, ruleRef.Terms[pos].Value))
            {
                return null;
            }
        }

        return conds;
    }

    // compile.go originNote: where the condition's term gets its value, if that is known.
    private static string OriginNote(CompilerContext context, DynamicRef edge, Rule rule, CauseCondition cond)
    {
        switch (edge.Ref.Terms[cond.Pos].Value)
        {
            case Ref r:
                return r.Terms[0].Value is Var { Name: "data" } ? "rule values aren't known at compile time" : string.Empty;
            case Var v when edge.Origins.TryGetValue(v.Name, out var o):
                var term = RegoText.Format(cond.Term);
                switch (o.Kind)
                {
                    case OriginKind.Input:
                        return $"{term} comes from {RegoText.Format(Rewrite(context, o.Ref!))}";
                    case OriginKind.Rule:
                        return $"{term} comes from rule {RegoText.Format(o.Ref!)}, whose value isn't known at compile time";
                    case OriginKind.Collection:
                        var members = ValueMembers(o.Collection!) ?? [];
                        return members.Count > MaxOriginMembers
                            ? $"{term} is one of {members.Count} values"
                            : $"{term} is one of {RegoText.Format(o.Collection!)}";
                    case OriginKind.Builtin:
                        return $"{term} is computed by {o.Builtin}";
                    case OriginKind.HeadKey:
                        return $"{term} is a key of {RuleText(context, rule)}";
                    case OriginKind.HeadArg:
                        return $"{term} is an argument of {RuleText(context, rule)}";
                }

                break;
        }

        return string.Empty;
    }

    // compile.go uncheckedCondition: a condition on a variable that can't hold the value, either one from a collection
    // that doesn't hold it, as narrowing gave up on the collection, or one computed by a builtin whose result type
    // rules it out. The condition can't be met as stated.
    private static CauseCondition? UncheckedCondition(DynamicRef edge, List<CauseCondition> conds)
    {
        foreach (var cond in conds)
        {
            if (edge.Ref.Terms[cond.Pos].Value is not Var v || !edge.Origins.TryGetValue(v.Name, out var o))
            {
                continue;
            }

            switch (o.Kind)
            {
                case OriginKind.Collection:
                    var members = ValueMembers(o.Collection!) ?? [];
                    if (!members.Any(m => RegoText.Equal(m, cond.Value.Value)))
                    {
                        return cond;
                    }

                    break;
                case OriginKind.Builtin:
                    if (!BuiltinMayReturn(o.Builtin!, cond.Value.Value))
                    {
                        return cond;
                    }

                    break;
            }
        }

        return null;
    }

    // compile.go builtinMayReturn: whether the builtin's declared result type admits the scalar value. Anything it
    // can't tell is admitted.
    private static bool BuiltinMayReturn(string name, AstValue value)
    {
        if (!BuiltinCatalog.Opa_1_23_0.TryGet(name, out var builtin) || builtin.Decl.Result is not { } result)
        {
            return true;
        }

        RegoType? type = value switch
        {
            NullValue => NullType.Instance,
            BooleanValue => BooleanType.Instance,
            NumberValue => NumberType.Instance,
            StringValue => StringType.Instance,
            _ => null,
        };

        // types.Contains.
        return type is null || (result is AnyType any ? any.Of.Count == 0 || any.Of.Contains(type) : result == type);
    }

    private static bool IsRegoImport(Import import, string version) =>
        import.Path.Value is Ref { Terms: [{ Value: Var { Name: "rego" } }, { Value: StringValue s }] } && s.Value == version;

    // policy.go Import.String.
    private static string FormatImport(Import import) =>
        "import " + RegoText.Format(import.Path) + (import.Alias is null ? string.Empty : " as " + import.Alias);

    // rego_v1.go checkRootDocumentOverrides.
    private static List<Diagnostic> CheckRootDocumentOverrides(Module module)
    {
        var errors = new List<Diagnostic>();
        foreach (var rule in module.Rules)
        {
            // WalkRules' callback returns true here, so else clauses are not visited.
            var name = rule.Head.Reference.Terms[0].Value switch
            {
                Var v => v.Name,
                Ref { Terms: [{ Value: Var v }] } => v.Name,
                _ => rule.Head.Name,
            };
            if (name is not null && ReservedVars.Contains(name))
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"rules must not shadow {name} (use a different rule name)", rule.Location));
            }

            foreach (var arg in rule.Head.Args)
            {
                if (IsRootDocument(arg))
                {
                    errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"args must not shadow {RegoText.Format(arg)} (use a different variable name)", arg.Location));
                }
            }
        }

        errors.AddRange(CheckVariableOverrides(module));
        return errors;
    }

    // rego_v1.go checkRootDocumentOverrides, the part that applies to queries: `data := ...` / `input := ...`.
    internal static List<Diagnostic> CheckVariableOverrides(object node)
    {
        var errors = new List<Diagnostic>();
        new AstVisitor(x =>
        {
            if (x is Expr { Terms: CallTerms { Terms.Count: >= 2 } call } expr
                && call.Terms[0].Value is Ref { Terms: [{ Value: Var { Name: "assign" } }] })
            {
                var operand = RegoText.Format(call.Terms[1]);
                if (ReservedVars.Contains(operand))
                {
                    errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"variables must not shadow {operand} (use a different variable name)", expr.Location));
                }
            }

            return false;
        }).Walk(node);
        return errors;
    }

    private static bool IsRootDocument(Term term) =>
        term.Value is Ref { Terms: [{ Value: Var { Name: "data" or "input" } }] };

    // compile.go causeCondition: the term at Pos of a ref, shown with rewritten vars, and the value it needs to
    // select a rule.
    private sealed record CauseCondition(int Pos, Term Term, Term Value);

    // compile.go originKind: where a variable gets its value.
    private enum OriginKind
    {
        Input = 1,
        Rule,
        Collection,
        Builtin,
        HeadKey,
        HeadArg,
    }

    // compile.go varOrigin. Ref is set for Input and Rule, Collection for Collection, Builtin for Builtin.
    private sealed record VarOrigin(OriginKind Kind, Ref? Ref = null, AstValue? Collection = null, string? Builtin = null);

    // compile.go dynamicRef (dynamicEdge): a ref as written, to show in errors, and the ref that selects its rules,
    // which narrowing may have made more specific. Bound holds the variables that may have a value when the ref is
    // evaluated, Origins where the ref's variables get theirs, and Rules the rules the ref may select.
    private sealed class DynamicRef(Ref reference, Ref sel, IReadOnlySet<string> bound, Dictionary<string, VarOrigin> origins)
    {
        public Ref Ref { get; } = reference;

        public Ref Sel { get; } = sel;

        public IReadOnlySet<string> Bound { get; } = bound;

        public Dictionary<string, VarOrigin> Origins { get; } = origins;

        public List<Rule> Rules { get; } = [];
    }

    // compile.go ruleDependency: a ref and a rule it selects, while working out a rule's dynamic refs.
    private sealed record RuleDependency(Ref Src, Ref Sel, int At, HashSet<string> Bound, Rule Rule, bool IsStatic);

    // compile.go Graph.dynamicCauseOf over the rules as SetGraph saw them, falling back to the current rules when a
    // rule can't be matched up by position (module, rule index, else depth).
    private sealed class RecursionCauses(GraphWorld? snapshot, GraphWorld current)
    {
        public DynamicRef? CauseOf(Rule u, Rule v)
        {
            if (snapshot is not null
                && current.PositionOf(u) is { } pu && snapshot.RuleAt(pu) is { } su
                && current.PositionOf(v) is { } pv && snapshot.RuleAt(pv) is { } sv
                && snapshot.CauseOf(su, sv) is { } cause)
            {
                return cause;
            }

            return current.CauseOf(u, v);
        }
    }

    // A set of modules with their rule tree, and the dynamic refs of their rules, worked out on demand.
    private sealed class GraphWorld(IReadOnlyList<(string Name, Module Module)> modules, RuleTreeNode tree)
    {
        private Dictionary<Rule, (string, int, int)>? positions;
        private Dictionary<(string, int, int), Rule>? rules;
        private Dictionary<Rule, Ref>? packages;
        private readonly Dictionary<Rule, Dictionary<Rule, DynamicRef>> causes = new(ReferenceEqualityComparer.Instance);

        public (string, int, int)? PositionOf(Rule rule)
        {
            this.Index();
            return this.positions!.TryGetValue(rule, out var p) ? p : null;
        }

        public Rule? RuleAt((string, int, int) position)
        {
            this.Index();
            return this.rules!.GetValueOrDefault(position);
        }

        // compile.go Graph.dynamicCauseOf: the first ref in u that may select v only through a variable term.
        public DynamicRef? CauseOf(Rule u, Rule v)
        {
            if (!this.causes.TryGetValue(u, out var byRule))
            {
                byRule = new Dictionary<Rule, DynamicRef>(ReferenceEqualityComparer.Instance);
                var refs = this.DynamicRefs(u);
                for (var i = refs.Count - 1; i >= 0; i--)
                {
                    foreach (var b in refs[i].Rules)
                    {
                        for (var node = b; node is not null; node = node.Else)
                        {
                            byRule[node] = refs[i];
                        }
                    }
                }

                this.causes[u] = byRule;
            }

            return byRule.GetValueOrDefault(v);
        }

        // Rule.Ref() without Rule.Module, which rewritten rules may not carry.
        private Ref RuleRef(Rule rule)
        {
            this.Index();
            return RegoText.Extend(this.packages!.TryGetValue(rule, out var pkg) ? pkg : rule.Module!.Package.Path, rule.Head.Reference);
        }

        private void Index()
        {
            if (this.positions is not null)
            {
                return;
            }

            this.positions = new(ReferenceEqualityComparer.Instance);
            this.rules = [];
            this.packages = new(ReferenceEqualityComparer.Instance);
            foreach (var (name, module) in modules)
            {
                for (var i = 0; i < module.Rules.Count; i++)
                {
                    var depth = 0;
                    for (var r = module.Rules[i]; r is not null; r = r.Else, depth++)
                    {
                        this.positions[r] = (name, i, depth);
                        this.rules[(name, i, depth)] = r;
                        this.packages[r] = module.Package.Path;
                    }
                }
            }
        }

        // compile.go NewGraph for one rule, then Graph.addDynamic: the refs in a that may select rules only through a
        // variable term, leaving out rules another ref selects outright.
        private List<DynamicRef> DynamicRefs(Rule a)
        {
            var deps = new List<RuleDependency>();
            var dynamic = false;

            // bound is cached for the expression at index; refs in one expression share it.
            HashSet<string> bound = [];
            var index = -1;

            WalkRuleDependencies(a, r => RuleGraph.GetRulesDynamic(tree, r, this.RuleRef), (src, sel, hasVar, at, b) =>
            {
                var isStatic = true;
                if (hasVar)
                {
                    if (index != at)
                    {
                        (bound, index) = (VarsBefore(a, at), at);
                    }

                    isStatic = RefSelectsRule(sel, this.RuleRef(b), bound, null);
                    dynamic |= !isStatic;
                }

                deps.Add(new RuleDependency(src, sel, at, bound, b, isStatic));
            });

            var refs = new List<DynamicRef>();
            if (!dynamic)
            {
                return refs;
            }

            var selectedStatically = new HashSet<Rule>(deps.Where(d => d.IsStatic).Select(d => d.Rule), ReferenceEqualityComparer.Instance);
            foreach (var dep in deps)
            {
                if (selectedStatically.Contains(dep.Rule))
                {
                    continue;
                }

                // A ref's dependencies are consecutive, one run per expansion.
                if (refs.Count == 0 || !ReferenceEquals(refs[^1].Ref, dep.Src))
                {
                    refs.Add(new DynamicRef(dep.Src, dep.Sel, dep.Bound, VarOrigins(a, dep.At, dep.Sel)));
                }

                refs[^1].Rules.Add(dep.Rule);
            }

            return refs;
        }
    }

    // compile.go maxRefExpansion: how many concrete refs one ref is narrowed into.
    private const int MaxRefExpansion = 64;

    // compile.go walkRuleDependencies, as RuleGraph walks it: calls f with each ref as written, the ref narrowed if
    // that leaves a single ref (as written otherwise), whether the ref has a non-constant term, the index of the body
    // expression it's in (Body.Count for the head), and each rule the ref may select.
    private static void WalkRuleDependencies(Rule rule, Func<Ref, IReadOnlyList<Rule>> list, Action<Ref, Ref, bool, int, Rule> f)
    {
        List<(int Index, string Name, List<AstValue> Values)>? bindings = null;
        Dictionary<string, List<AstValue>>? known = null;
        var index = -1;
        var at = 0;

        void Dependencies(Ref src, Ref sel, Ref reference, bool hasVar)
        {
            foreach (var b in list(reference))
            {
                f(src, sel, hasVar, at, b);
            }
        }

        bool Visit(Ref reference)
        {
            if (!reference.Terms.Skip(1).Any(t => !RegoText.IsConstant(t.Value)))
            {
                Dependencies(reference, reference, reference, false);
                return false;
            }

            bindings ??= OrderedVarBindings(rule.Body);
            if (index != at)
            {
                (known, index) = (KnownBefore(bindings, at), at);
            }

            if (known is null)
            {
                Dependencies(reference, reference, reference, true);
                return false;
            }

            var expanded = ExpandRefVars(reference, known);
            var sel = expanded.Count == 1 ? expanded[0] : reference;
            foreach (var e in expanded)
            {
                Dependencies(reference, sel, e, true);
            }

            return false;
        }

        for (var i = 0; i < rule.Body.Exprs.Count; i++)
        {
            at = i;
            AstVisitor.WalkRefs(rule.Body.Exprs[i], Visit);
        }

        at = rule.Body.Exprs.Count;
        AstVisitor.WalkRefs(rule.Head, Visit);
    }

    // compile.go orderedVarBindings: the variables the top-level body binds to a finite set of constant values, in
    // body order, first binding per variable.
    private static List<(int Index, string Name, List<AstValue> Values)> OrderedVarBindings(Body body)
    {
        var bindings = new List<(int, string, List<AstValue>)>();
        var known = new Dictionary<string, List<AstValue>>(StringComparer.Ordinal);
        for (var i = 0; i < body.Exprs.Count; i++)
        {
            var expr = body.Exprs[i];
            if (!AstCopy.IsEquality(expr) || expr.Negated || expr.With.Count > 0
                || Operand(expr, 0) is not { } lhs || Operand(expr, 1) is not { } rhs)
            {
                continue;
            }

            (string Name, List<AstValue> Values)? binding =
                lhs.Value is Var lv && TermValues(rhs.Value, known) is { } rv ? (lv.Name, rv)
                : rhs.Value is Var rvar && TermValues(lhs.Value, known) is { } lvals ? (rvar.Name, lvals)
                : null;
            if (binding is not var (name, values) || known.ContainsKey(name))
            {
                continue;
            }

            known[name] = values;
            bindings.Add((i, name, values));
        }

        return bindings;
    }

    // compile.go knownBefore.
    private static Dictionary<string, List<AstValue>>? KnownBefore(List<(int Index, string Name, List<AstValue> Values)> bindings, int index)
    {
        Dictionary<string, List<AstValue>>? known = null;
        foreach (var b in bindings.TakeWhile(b => b.Index < index))
        {
            known ??= new Dictionary<string, List<AstValue>>(StringComparer.Ordinal);
            known[b.Name] = b.Values;
        }

        return known;
    }

    // policy.go Expr.Operand.
    private static Term? Operand(Expr expr, int pos) =>
        expr.Terms is CallTerms ct && pos + 1 < ct.Terms.Count ? ct.Terms[pos + 1] : null;

    // compile.go termValues: null means "cannot resolve", empty means "provably no value".
    private static List<AstValue>? TermValues(AstValue value, IReadOnlyDictionary<string, List<AstValue>> known) => value switch
    {
        Var v => known.TryGetValue(v.Name, out var values) ? values : null,
        Ref r => RefValues(r, known),
        _ when RegoText.IsConstant(value) => [value],
        _ => null,
    };

    // compile.go refValues.
    private static List<AstValue>? RefValues(Ref reference, IReadOnlyDictionary<string, List<AstValue>> known)
    {
        if (TermValues(reference.Terms[0].Value, known) is not { } values)
        {
            return null;
        }

        foreach (var term in reference.Terms.Skip(1))
        {
            var next = new List<AstValue>();
            foreach (var value in values)
            {
                if (RegoText.IsConstant(term.Value))
                {
                    if (Get(value, term.Value) is { } member)
                    {
                        next.Add(member);
                    }
                }
                else if (ValueMembers(value) is { } members)
                {
                    next.AddRange(members);
                }
                else
                {
                    return null;
                }
            }

            if (next.Count > MaxRefExpansion)
            {
                return null;
            }

            values = next;
        }

        return values;
    }

    // term.go Term.Get on a constant collection.
    private static AstValue? Get(AstValue collection, AstValue key) => collection switch
    {
        ObjectValue o => o.Items.FirstOrDefault(i => RegoText.Equal(i.Key.Value, key))?.Value.Value,
        ArrayValue a => key is NumberValue n
            && long.TryParse(n.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)
            && i >= 0 && i < a.Elements.Count
            ? a.Elements[(int)i].Value
            : null,
        SetValue s => s.Elements.Any(e => RegoText.Equal(e.Value, key)) ? key : null,
        _ => null,
    };

    // compile.go valueMembers: every member of a constant collection, sets and objects by sorted key.
    private static List<AstValue>? ValueMembers(AstValue value) => value switch
    {
        ArrayValue a => [.. a.Elements.Select(e => e.Value)],
        SetValue s => [.. AstComparer.Sorted(s.Elements).Select(e => e.Value)],
        ObjectValue o => [.. AstComparer.SortedItems(o).Select(i => i.Value.Value)],
        _ => null,
    };

    // compile.go expandRefVars: the concrete refs the ref can resolve to; never empty.
    private static List<Ref> ExpandRefVars(Ref reference, IReadOnlyDictionary<string, List<AstValue>> known)
    {
        var expanded = new List<Ref> { reference };
        for (var i = 1; i < reference.Terms.Count; i++)
        {
            if (RegoText.IsConstant(reference.Terms[i].Value)
                || TermValues(reference.Terms[i].Value, known) is not { Count: > 0 } values
                || expanded.Count * values.Count > MaxRefExpansion)
            {
                continue;
            }

            var next = new List<Ref>(expanded.Count * values.Count);
            foreach (var prefix in expanded)
            {
                foreach (var value in values)
                {
                    var terms = prefix.Terms.ToArray();
                    terms[i] = new Term(value) { Location = prefix.Terms[i].Location };
                    next.Add(new Ref(terms));
                }
            }

            expanded = next;
        }

        return expanded;
    }

    // compile.go varsBefore: the variables in the head and in the body expressions ahead of index.
    private static HashSet<string> VarsBefore(Rule rule, int index)
    {
        var vars = new HashSet<string>(StringComparer.Ordinal);
        AstVisitor.WalkVars(rule.Head, v => vars.Add(v.Name));
        for (var i = 0; i < Math.Min(index, rule.Body.Exprs.Count); i++)
        {
            AstVisitor.WalkVars(rule.Body.Exprs[i], v => vars.Add(v.Name));
        }

        return vars;
    }

    // compile.go refSelectsRule: whether the ref selects the rule whatever its variable terms hold. ruleRef carries the
    // rule name as a string, as Rule.Ref() does. If positions is non-null, it collects the terms of the ref that must
    // equal the rule's ref for the ref to select it.
    private static bool RefSelectsRule(Ref reference, Ref ruleRef, IReadOnlySet<string> bound, List<int>? positions)
    {
        var refTerms = reference.Terms;
        var ruleTerms = ruleRef.Terms;
        var isStatic = true;
        for (var i = 1; i < Math.Min(refTerms.Count, ruleTerms.Count); i++)
        {
            if (!RegoText.IsConstant(ruleTerms[i].Value))
            {
                continue;
            }

            var term = refTerms[i].Value;
            if (term is Var v && !bound.Contains(v.Name) && refTerms.Count(t => t.Value is Var x && x.Name == v.Name) == 1)
            {
                continue;
            }

            if (RegoText.IsConstant(term))
            {
                if (!RegoText.Equal(term, ruleTerms[i].Value))
                {
                    return false;
                }

                continue;
            }

            if (positions is null)
            {
                return false;
            }

            isStatic = false;
            positions.Add(i);
        }

        return isStatic;
    }

    // compile.go varOrigins: where the variables in reference, in the body expression at index, get their values: from
    // the rule's head, or the expressions ahead of it.
    private static Dictionary<string, VarOrigin> VarOrigins(Rule rule, int index, Ref reference)
    {
        var exprs = rule.Body.Exprs;
        var bindings = new Dictionary<string, Term>(StringComparer.Ordinal);
        var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < Math.Min(index, exprs.Count); i++)
        {
            var expr = exprs[i];
            if (expr.Negated || expr.With.Count > 0)
            {
                continue;
            }

            if (AstCopy.IsEquality(expr))
            {
                if (Operand(expr, 0) is { } lhs && Operand(expr, 1) is { } rhs)
                {
                    if (lhs.Value is Var lv)
                    {
                        bindings.TryAdd(lv.Name, rhs);
                    }

                    if (rhs.Value is Var rv)
                    {
                        bindings.TryAdd(rv.Name, lhs);
                    }
                }

                continue;
            }

            // A builtin's output is its extra, last operand.
            if (expr.Terms is not CallTerms call)
            {
                continue;
            }

            var name = RegoText.Format(call.Terms[0]);
            if (BuiltinCatalog.Opa_1_23_0.TryGet(name, out var builtin)
                && call.Terms.Count - 1 == builtin.Decl.Args.Count + 1
                && call.Terms[^1].Value is Var output)
            {
                outputs[output.Name] = name;
            }
        }

        var head = new Dictionary<string, OriginKind>(StringComparer.Ordinal);
        foreach (var t in rule.Head.Reference.Terms.Skip(1))
        {
            if (t.Value is Var v)
            {
                head[v.Name] = OriginKind.HeadKey;
            }
        }

        if (rule.Head.Key?.Value is Var key)
        {
            head[key.Name] = OriginKind.HeadKey;
        }

        foreach (var t in rule.Head.Args)
        {
            if (t.Value is Var v)
            {
                head[v.Name] = OriginKind.HeadArg;
            }
        }

        // A binding chain is followed only as far as it can be in a body of this size; anything longer loops.
        VarOrigin? Resolve(string v, int depth)
        {
            if (depth > exprs.Count)
            {
                return null;
            }

            if (outputs.TryGetValue(v, out var name))
            {
                return new VarOrigin(OriginKind.Builtin, Builtin: name);
            }

            if (bindings.TryGetValue(v, out var t))
            {
                switch (t.Value)
                {
                    case Var x:
                        return Resolve(x.Name, depth + 1);

                    // Show where values come from, not the index the body reads them by.
                    case Ref x when x.Terms[0].Value is Var { Name: "input" }:
                        return new VarOrigin(OriginKind.Input, Ref: ConstantPrefix(x));
                    case Ref x when x.Terms[0].Value is Var { Name: "data" }:
                        return new VarOrigin(OriginKind.Rule, Ref: ConstantPrefix(x));
                    case Ref x when x.Terms.Count == 2 && !RegoText.IsConstant(x.Terms[1].Value)
                                    && CollectionValue(x.Terms[0], bindings, depth) is { } c:
                        return new VarOrigin(OriginKind.Collection, Collection: c);
                }
            }

            return head.TryGetValue(v, out var kind) ? new VarOrigin(kind) : null;
        }

        var origins = new Dictionary<string, VarOrigin>(StringComparer.Ordinal);
        foreach (var t in reference.Terms.Skip(1))
        {
            if (t.Value is Var v && Resolve(v.Name, 0) is { } o)
            {
                origins[v.Name] = o;
            }
        }

        return origins;
    }

    // compile.go collectionValue: resolves term to a constant collection, directly or through a variable bound to one.
    private static AstValue? CollectionValue(Term term, Dictionary<string, Term> bindings, int depth)
    {
        for (; depth <= bindings.Count && term.Value is Var v; depth++)
        {
            if (!bindings.TryGetValue(v.Name, out var next))
            {
                return null;
            }

            term = next;
        }

        return term.Value is ArrayValue or SetValue or ObjectValue && RegoText.IsConstant(term.Value) ? term.Value : null;
    }

    // term.go Ref.ConstantPrefix: the head plus the leading run of constant terms.
    private static Ref ConstantPrefix(Ref reference)
    {
        for (var i = 1; i < reference.Terms.Count; i++)
        {
            if (!RegoText.IsConstant(reference.Terms[i].Value))
            {
                return new Ref([.. reference.Terms.Take(i)]);
            }
        }

        return reference;
    }
}
