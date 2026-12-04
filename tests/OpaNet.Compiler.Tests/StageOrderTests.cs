// -----------------------------------------------------------------------
// <copyright file="StageOrderTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>Stage 3.2: the pipeline runs OPA's stages, named as upstream names them, in upstream order (C-10).</summary>
[TestClass]
public sealed class StageOrderTests
{
    // Transcribed by hand from open-policy-agent/opa v1/ast/compile.go NewCompiler (lines 459-497) at commit
    // 7c0ba9d (v1.23.0). Kept independent of StageNames.Upstream so a drift in either is caught.
    private static readonly string[] UpstreamStages =
    [
        "ResolveRefs",
        "CheckUnusedImports",
        "InitLocalVarGen",
        "RewriteRuleHeadRefs",
        "CheckKeywordOverrides",
        "CheckDuplicateImports",
        "RemoveImports",
        "SetModuleTree",
        "SetRuleTree",
        "RewriteLocalVars",
        "RewriteTemplateStrings",
        "CheckVoidCalls",
        "RewritePrintCalls",
        "RewriteExprTerms",
        "ParseMetadataBlocks",
        "SetAnnotationSet",
        "RewriteRegoMetadataCalls",
        "SetGraph",
        "RewriteComprehensionTerms",
        "RewriteRefsInHead",
        "RewriteWithValues",
        "CheckRuleConflicts",
        "CheckUndefinedFuncs",
        "CheckSafetyRuleHeads",
        "CheckSafetyRuleBodies",
        "RewriteEquals",
        "RewriteDynamicTerms",
        "RewriteTestRulesForTracing",
        "CheckRecursion",
        "CheckTypes",
        "CheckUnsafeBuiltins",
        "CheckDeprecatedBuiltins",
        "BuildRuleIndices",
        "BuildComprehensionIndices",
        "BuildRequiredCapabilities",
    ];

    [TestMethod]
    public void DefaultPipeline_StageNames_EqualTheUpstreamListInOrder()
    {
        var pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

        pipeline.StageNames.Should().Equal(UpstreamStages);
        StageNames.Upstream.Should().Equal(UpstreamStages);
    }

    [TestMethod]
    public void DefaultPipeline_ValidModule_RunsEveryStageInOrder()
    {
        var result = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)
            .Compile(PipelineTestModules.Parse("package x\n\np := 1\n"));

        result.Errors.Should().BeEmpty();
        result.ExecutedStages.Should().Equal(UpstreamStages);
    }
}
