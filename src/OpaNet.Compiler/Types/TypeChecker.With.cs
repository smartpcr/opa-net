// -----------------------------------------------------------------------
// <copyright file="TypeChecker.With.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: withEnv,
// relaxedDependents and checkExprWith.
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content><c>with</c> modifiers: the environment an expression is checked in, and replacement arities.</content>
public sealed partial class TypeChecker
{
    // withEnv: replaced documents get the union of their own and their replacement's type, and the rules depending
    // on a replaced target are relaxed to any. A replaced function keeps its declaration, checked by CheckExprWith.
    private TypeEnv WithEnv(TypeEnv env, Expr expr)
    {
        var cpy = env;
        var targets = new List<(Ref Target, RegoType Type)>();
        foreach (var w in expr.With)
        {
            if (w.Target.Value is not Ref target)
            {
                continue;
            }

            var targetType = env.GetByRef(target);
            var isFunc = targetType is FunctionType;
            if (this.RelaxedDependents(target, isFunc) is { } tree)
            {
                cpy = cpy.WrapWith(tree);
            }

            if (!isFunc)
            {
                // A non-ground target replaces an unknown part of the document: nothing more specific than any is known.
                RegoType tpe = RegoTypes.A;
                if (IsGroundRef(target) && targetType is not null && env.GetByValue(w.Value.Value) is { } valueType)
                {
                    tpe = RegoTypes.Or(targetType, valueType) ?? RegoTypes.A;
                }

                targets.Add((RegoText.GroundPrefix(target), tpe));
            }
        }

        if (targets.Count == 0)
        {
            return cpy;
        }

        // Wrapped last, so a replaced document keeps its replacement's type even if another modifier relaxes it.
        cpy = cpy.WrapWith();
        foreach (var (target, tpe) in targets)
        {
            cpy.Tree.Put(target.Terms, tpe);
        }

        return cpy;
    }

    // relaxedDependents: a tree typing every rule depending on the target as any, shared per target.
    private TypeTreeNode? RelaxedDependents(Ref target, bool isFunc)
    {
        if (this.DependentsResolver is null)
        {
            return null;
        }

        var key = (isFunc ? "f:" : string.Empty) + RegoText.Format(target);
        if (this.withTrees.TryGetValue(key, out var cached))
        {
            return cached;
        }

        TypeTreeNode? tree = null;
        var targetText = RegoText.Format(target);
        foreach (var dependent in this.DependentsResolver(target))
        {
            if (isFunc && RegoText.Format(dependent) == targetText)
            {
                continue;
            }

            tree ??= new TypeTreeNode(null);
            tree.Put(dependent.Terms, RegoTypes.A);
        }

        return this.withTrees[key] = tree;
    }

    // checkExprWith: a function replaced by another function must accept the same arguments.
    private TypeCheckError? CheckExprWith(TypeEnv env, Expr expr)
    {
        foreach (var w in expr.With)
        {
            if (env.GetByValue(w.Target.Value) is FunctionType target
                && env.GetByValue(w.Value.Value) is FunctionType value
                && !Unifies(target, value))
            {
                var name = RegoText.Format(w.Target.Value);
                var have = value.Args.ToList();
                this.builtins.TryGet(name, out var descriptor);
                var want = FormatWant(target, descriptor, withResult: false);
                return new TypeCheckError(
                    Diagnostic.Error(DiagnosticCodes.TypeError, name + ": arity mismatch", w.Location) with { Details = ArgLines(have, want.Args, want.Variadic) },
                    have.Any(RegoTypes.Nil));
            }
        }

        return null;
    }
}
