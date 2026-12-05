// -----------------------------------------------------------------------
// <copyright file="NegationV2Stage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Mirrors the v2 `not` handling of open-policy-agent/opa v1/ast/parser.go (parseLiteralExpr with notBodies, which
// builds an *ast.Not over an implicit body) at commit 7c0ba9d (v1.23.0), Apache-2.0. Upstream has no separate
// compiler stage for it; OpaNet adds one so the switch is decided per module by the compiler (C-6).

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>RewriteNegationV2</c> (C-6): in a module whose effective Rego version is V2, every negated expression
/// <c>not e</c> becomes a <see cref="Not"/> over the implicit body <c>{ e }</c>. Later stages (notably
/// <c>RewriteExprTerms</c> and <c>RewriteDynamicTerms</c>) then expand <c>e</c> inside that body, so an undefined
/// intermediate makes the <c>not</c> succeed. Modules at V1 keep the negated expression, whose expansion lands in the
/// enclosing body (an undefined intermediate makes the rule fail).
/// </summary>
/// <remarks>
/// The V2 parser already lowers <c>not</c> to <see cref="Not"/>, so for parsed modules this stage normalizes only
/// what reached the compiler as a negated expression: modules lowered at V1 whose version was then raised to V2
/// (a bundle manifest's <c>rego_version</c>), or ASTs built in code. The result has the shape the V2 lowerer gives:
/// the inner expression takes the statement's location and the <c>with</c> modifiers stay on the outer expression.
/// </remarks>
internal static class NegationV2Stage
{
    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.RewriteNegationV2, context =>
    {
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            if (!AppliesTo(module) || !ContainsNegatedExpr(module))
            {
                continue;
            }

            var rewriter = new Rewriter();
            context.SetModule(name, ResolveRefsStage.CopyModule(module, [.. module.Rules.Select(rewriter.Rule)]));
        }
    });

    /// <summary>Gets a value indicating whether v2 <c>not</c> semantics apply to <paramref name="module"/>.</summary>
    /// <param name="module">The module.</param>
    /// <returns><see langword="true"/> when the module's effective version is V2 or later.</returns>
    public static bool AppliesTo(Module module) => module.RegoVersion >= RegoVersion.V2;

    /// <summary>Wraps <paramref name="expr"/>, a negated expression, in a <see cref="Not"/> over an implicit body.</summary>
    /// <param name="expr">The negated expression.</param>
    /// <returns>The expression <c>not { e }</c> with <see cref="Not.ExplicitBody"/> unset.</returns>
    public static Expr Wrap(Expr expr)
    {
        var inner = new Expr
        {
            Index = 0,
            Generated = expr.Generated,
            Terms = expr.Terms,
            Location = expr.Location,
        };
        return new Expr
        {
            Index = expr.Index,
            Generated = expr.Generated,
            Terms = new Not { Body = new Body([inner]), Location = expr.Location },
            With = expr.With,
            Location = expr.Location,
        };
    }

    private static bool ContainsNegatedExpr(Module module)
    {
        var found = false;
        new AstVisitor(x => found = found || x is Expr { Negated: true }).Walk(module);
        return found;
    }

    private sealed class Rewriter : AstRebuilder
    {
        public override Expr Expr(Expr e)
        {
            var rebuilt = base.Expr(e);
            return rebuilt.Negated ? Wrap(rebuilt) : rebuilt;
        }
    }
}
