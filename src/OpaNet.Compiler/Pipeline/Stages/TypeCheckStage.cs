// -----------------------------------------------------------------------
// <copyright file="TypeCheckStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/compile.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: checkTypes and
// rewriteVarsInRef, the input schema load in init and dependentRuleRefs. Undefined function calls are never allowed
// (allowUndefinedFuncCalls is false, as in `opa`).
namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using System.Runtime.CompilerServices;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;

/// <summary>The <c>CheckTypes</c> stage.</summary>
public static class TypeCheckStage
{
    private static readonly ConditionalWeakTable<RuleGraph, IReadOnlyDictionary<Rule, List<Rule>>> ReverseDependencies = new();

    /// <summary>Gets <c>CheckTypes</c>: infers the types of rules, refs and calls and records <c>rego_type_error</c>s.</summary>
    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.CheckTypes, Run);

    private static void Run(CompilerContext context)
    {
        // Recursion is caught in an earlier stage, so the graph sorts.
        var sorted = context.Graph?.Sort() ?? [];
        var checker = new TypeChecker(context.Capabilities.Catalog, r => RewriteVars(r, context.RewrittenVars), context.Schemas)
        {
            InputType = InputType(context),
            RuleSchemas = context.UseTypeCheckAnnotations && context.AnnotationSet is { } annotations ? r => RuleSchemas(context, annotations, r) : null,
            DependentsResolver = r => DependentRuleRefs(context, r),
        };
        var (env, errs) = checker.CheckTypes(checker.Env(), sorted, context.RuleRef);
        context.ErrorRecoverable([.. errs]);
        context.TypeEnv = env;
    }

    // init's "load the global input schema": the schema at schema.input types input.
    private static RegoType? InputType(CompilerContext context)
    {
        if (context.Schemas?.Get(SchemaSet.RootRef) is not { } schema)
        {
            return null;
        }

        try
        {
            return SchemaSet.LoadType(schema);
        }
        catch (SchemaException e)
        {
            context.ErrorRecoverable(Diagnostic.Error(DiagnosticCodes.TypeError, e.Message, null));
            return null;
        }
    }

    // getRuleAnnotation: subpackages, package, document and rule scopes, outermost first.
    private static IEnumerable<SchemaAnnotation> RuleSchemas(CompilerContext context, AnnotationSet annotations, Rule rule)
    {
        var module = context.ModuleOf(rule);
        var name = context.Modules.First(m => ReferenceEquals(m.Value, module)).Key;
        var scopes = annotations.GetSubpackagesScope(module.Package.Path)
            .Append(annotations.GetPackageScope(module.Package))
            .Append(annotations.GetDocumentScope(AnnotationSet.RulePath(module.Package, rule)))
            .Concat(annotations.GetRuleScope(name, rule));
        return scopes.OfType<Annotations>().SelectMany(a => a.Schemas);
    }

    // dependentRuleRefs: the rules the ref may refer to and, transitively, the rules depending on them.
    internal static List<Ref> DependentRuleRefs(CompilerContext context, Ref reference)
    {
        if (context.Graph is not { } graph || context.RuleTree is not { } tree)
        {
            return [];
        }

        var dependents = ReverseDependencies.GetValue(graph, BuildDependents);
        var refs = new List<Ref>();
        var visited = new HashSet<Rule>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<Rule>(RuleGraph.GetRulesDynamic(tree, reference, context.RuleRef).Reverse());
        while (stack.Count > 0)
        {
            var rule = stack.Pop();
            if (!visited.Add(rule))
            {
                continue;
            }

            refs.Add(RegoText.GroundPrefix(context.RuleRef(rule)));
            foreach (var dependent in dependents.GetValueOrDefault(rule) ?? [])
            {
                stack.Push(dependent);
            }
        }

        return refs;
    }

    // A RuleGraph is immutable once built and SetGraph replaces it on recompile, so the reverse map is built once per
    // graph and shared by every TypeChecker copy and QueryCompiler.CheckTypes that resolves `with` dependents.
    private static IReadOnlyDictionary<Rule, List<Rule>> BuildDependents(RuleGraph graph)
    {
        var dependents = new Dictionary<Rule, List<Rule>>(ReferenceEqualityComparer.Instance);
        foreach (var rule in graph.Nodes)
        {
            foreach (var dependency in graph.Dependencies(rule))
            {
                (dependents.TryGetValue(dependency, out var list) ? list : dependents[dependency] = []).Add(rule);
            }
        }

        return dependents;
    }

    // rewriteVarsInRef: error messages name the vars the user wrote, not the generated ones.
    internal static Ref RewriteVars(Ref reference, IReadOnlyDictionary<string, string> rewritten) =>
        new(reference.Terms.Select(t => RewriteVars(t, rewritten)).ToList());

    private static Term RewriteVars(Term term, IReadOnlyDictionary<string, string> rewritten) =>
        term.Value switch
        {
            Var v when rewritten.TryGetValue(v.Name, out var original) => new Term(new Var(original)) { Location = term.Location },
            Ref r => new Term(RewriteVars(r, rewritten)) { Location = term.Location },
            _ => term,
        };
}
