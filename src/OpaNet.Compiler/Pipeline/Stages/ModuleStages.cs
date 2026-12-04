// -----------------------------------------------------------------------
// <copyright file="ModuleStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (checkKeywordOverrides, checkImports, removeImports,
// setModuleTree, setRuleTree, setGraph, checkRecursion, checkSelfPath) and v1/ast/rego_v1.go
// (checkDuplicateImports, checkRootDocumentOverrides) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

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

    /// <summary><c>SetGraph</c>.</summary>
    public static ICompilerStage SetGraph { get; } = new CompilerStage(StageNames.SetGraph, context =>
    {
        var tree = context.RuleTree ?? RuleTreeNode.Build(context.ModuleTree ?? ModuleTreeNode.Build(context.Modules), context.RuleRef);
        context.Graph = RuleGraph.Build(context.SortedModules, r => RuleGraph.GetRulesDynamic(tree, r, context.RuleRef));
    });

    /// <summary><c>CheckRecursion</c>: no rule may depend on itself.</summary>
    public static ICompilerStage CheckRecursion { get; } = new CompilerStage(StageNames.CheckRecursion, context =>
    {
        var graph = context.Graph;
        if (graph is null || context.RuleTree is null || graph.Sort() is not null)
        {
            return;
        }

        context.RuleTree.DepthFirst(node =>
        {
            foreach (var rule in node.Values)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    CheckSelfPath(context, graph, r);
                }
            }

            return false;
        });
    });

    // compile.go checkSelfPath. A cycle through a ref's variable term is only reported as possible.
    private static void CheckSelfPath(CompilerContext context, RuleGraph graph, Rule rule)
    {
        var path = graph.FindPath(rule, rule, staticOnly: false);
        if (path.Count == 0)
        {
            return;
        }

        var verb = "is";
        if (!graph.IsStatic(path))
        {
            var staticPath = graph.FindPath(rule, rule, staticOnly: true);
            if (staticPath.Count > 0)
            {
                path = staticPath;
            }
            else
            {
                verb = "may be";
            }
        }

        var names = string.Join(" -> ", path.Select(r => RegoText.Format(context.RuleRef(r))));
        context.Error(Diagnostic.Error(
            DiagnosticCodes.RecursionError,
            $"rule {RegoText.Format(context.RuleRef(rule))} {verb} recursive: {names}",
            rule.Location));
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
}
