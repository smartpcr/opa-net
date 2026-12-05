// -----------------------------------------------------------------------
// <copyright file="TypeCheckStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/compile.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: checkTypes and
// rewriteVarsInRef. Undefined function calls are never allowed (allowUndefinedFuncCalls is false, as in `opa`).
namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;

/// <summary>The <c>CheckTypes</c> stage.</summary>
public static class TypeCheckStage
{
    /// <summary>Gets <c>CheckTypes</c>: infers the types of rules, refs and calls and records <c>rego_type_error</c>s.</summary>
    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.CheckTypes, Run);

    private static void Run(CompilerContext context)
    {
        // Recursion is caught in an earlier stage, so the graph sorts.
        var sorted = context.Graph?.Sort() ?? [];
        var checker = new TypeChecker(context.Capabilities.Catalog, r => RewriteVars(r, context.RewrittenVars));
        var (env, errs) = checker.CheckTypes(checker.Env(), sorted, context.RuleRef);
        context.ErrorRecoverable([.. errs]);
        context.TypeEnv = env;
    }

    // rewriteVarsInRef: error messages name the vars the user wrote, not the generated ones.
    private static Ref RewriteVars(Ref reference, IReadOnlyDictionary<string, string> rewritten) =>
        new(reference.Terms.Select(t => RewriteVars(t, rewritten)).ToList());

    private static Term RewriteVars(Term term, IReadOnlyDictionary<string, string> rewritten) =>
        term.Value switch
        {
            Var v when rewritten.TryGetValue(v.Name, out var original) => new Term(new Var(original)) { Location = term.Location },
            Ref r => new Term(RewriteVars(r, rewritten)) { Location = term.Location },
            _ => term,
        };
}
