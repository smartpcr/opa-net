// -----------------------------------------------------------------------
// <copyright file="MetadataStages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (Compiler.parseMetadataBlocks, isRegoMetadataCall,
// Compiler.setAnnotationSet) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary><c>ParseMetadataBlocks</c> and <c>SetAnnotationSet</c>.</summary>
internal static class MetadataStages
{
    /// <summary>
    /// compile.go parseMetadataBlocks: only when some module calls <c>rego.metadata.chain</c> or
    /// <c>rego.metadata.rule</c>, modules parsed without annotations get their <c># METADATA</c> comments parsed and
    /// attached; the first module with metadata errors stops the stage.
    /// </summary>
    public static ICompilerStage ParseMetadataBlocks { get; } = new CompilerStage(StageNames.ParseMetadataBlocks, context =>
    {
        if (!context.SortedModules.Any(CallsRegoMetadata))
        {
            return;
        }

        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            if (module.Annotations.Count > 0)
            {
                continue;
            }

            var (parsed, errors) = AstLowerer.ParseMetadataBlocks(module);
            if (errors.Count > 0)
            {
                context.Error([.. errors]);
                return;
            }

            if (!ReferenceEquals(parsed, module))
            {
                context.SetModule(name, parsed);
            }
        }
    });

    /// <summary>compile.go setAnnotationSet: builds the annotation set over the modules sorted by name.</summary>
    public static ICompilerStage SetAnnotationSet { get; } = new CompilerStage(StageNames.SetAnnotationSet, context =>
    {
        var (set, errors) = AnnotationSet.Build(context.SortedNames.Select(n => (n, context.Modules[n])));
        foreach (var error in errors)
        {
            context.Error(error);
        }

        context.AnnotationSet = set;
    });

    internal static bool IsRegoMetadataCall(Expr e) =>
        e.Terms is CallTerms ct && ct.Terms[0].Value is Ref r && RegoText.Format(r) is "rego.metadata.chain" or "rego.metadata.rule";

    private static bool CallsRegoMetadata(Module module)
    {
        var found = false;
        new AstVisitor(x =>
        {
            found |= x is Expr e && IsRegoMetadataCall(e);
            return found;
        }).Walk(module);
        return found;
    }
}
