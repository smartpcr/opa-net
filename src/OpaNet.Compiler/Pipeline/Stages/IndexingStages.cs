// -----------------------------------------------------------------------
// <copyright file="IndexingStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (buildRuleIndices) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Compiler.Indexing;

/// <summary><c>BuildRuleIndices</c>: attaches a <see cref="RuleIndex"/> to every rule-tree node holding rules.</summary>
internal static class IndexingStages
{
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
}
