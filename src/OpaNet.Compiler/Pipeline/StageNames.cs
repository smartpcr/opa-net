// -----------------------------------------------------------------------
// <copyright file="StageNames.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (StageID constants and the stage list in NewCompiler)
// at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

/// <summary>The OPA compiler stage names (C-10), spelled as upstream's <c>StageID</c> values.</summary>
public static class StageNames
{
    public const string ResolveRefs = "ResolveRefs";
    public const string CheckUnusedImports = "CheckUnusedImports";
    public const string InitLocalVarGen = "InitLocalVarGen";
    public const string RewriteRuleHeadRefs = "RewriteRuleHeadRefs";
    public const string CheckKeywordOverrides = "CheckKeywordOverrides";
    public const string CheckDuplicateImports = "CheckDuplicateImports";
    public const string RemoveImports = "RemoveImports";
    public const string SetModuleTree = "SetModuleTree";
    public const string SetRuleTree = "SetRuleTree";
    public const string RewriteLocalVars = "RewriteLocalVars";
    public const string RewriteTemplateStrings = "RewriteTemplateStrings";
    public const string CheckVoidCalls = "CheckVoidCalls";
    public const string RewritePrintCalls = "RewritePrintCalls";
    public const string RewriteExprTerms = "RewriteExprTerms";
    public const string ParseMetadataBlocks = "ParseMetadataBlocks";
    public const string SetAnnotationSet = "SetAnnotationSet";
    public const string RewriteRegoMetadataCalls = "RewriteRegoMetadataCalls";
    public const string SetGraph = "SetGraph";
    public const string RewriteComprehensionTerms = "RewriteComprehensionTerms";
    public const string RewriteRefsInHead = "RewriteRefsInHead";
    public const string RewriteWithValues = "RewriteWithValues";
    public const string CheckRuleConflicts = "CheckRuleConflicts";
    public const string CheckUndefinedFuncs = "CheckUndefinedFuncs";
    public const string CheckSafetyRuleHeads = "CheckSafetyRuleHeads";
    public const string CheckSafetyRuleBodies = "CheckSafetyRuleBodies";
    public const string RewriteEquals = "RewriteEquals";
    public const string RewriteDynamicTerms = "RewriteDynamicTerms";
    public const string RewriteTestRulesForTracing = "RewriteTestRulesForTracing";
    public const string CheckRecursion = "CheckRecursion";
    public const string CheckTypes = "CheckTypes";
    public const string CheckUnsafeBuiltins = "CheckUnsafeBuiltins";
    public const string CheckDeprecatedBuiltins = "CheckDeprecatedBuiltins";
    public const string BuildRuleIndices = "BuildRuleIndices";
    public const string BuildComprehensionIndices = "BuildComprehensionIndices";
    public const string BuildRequiredCapabilities = "BuildRequiredCapabilities";

    /// <summary>
    /// OpaNet's v2 <c>not</c> stage (C-6). It has no upstream <c>StageID</c>: upstream's parser builds the v2 <c>not</c>
    /// body, while OpaNet decides it per module in the compiler. It is not part of <see cref="Upstream"/>.
    /// </summary>
    public const string RewriteNegationV2 = "RewriteNegationV2";

    /// <summary>The stages in upstream execution order (compile.go NewCompiler, lines 459-497 at the pin).</summary>
    public static IReadOnlyList<string> Upstream { get; } =
    [
        ResolveRefs, CheckUnusedImports, InitLocalVarGen, RewriteRuleHeadRefs, CheckKeywordOverrides,
        CheckDuplicateImports, RemoveImports, SetModuleTree, SetRuleTree, RewriteLocalVars, RewriteTemplateStrings,
        CheckVoidCalls, RewritePrintCalls, RewriteExprTerms, ParseMetadataBlocks, SetAnnotationSet,
        RewriteRegoMetadataCalls, SetGraph, RewriteComprehensionTerms, RewriteRefsInHead, RewriteWithValues,
        CheckRuleConflicts, CheckUndefinedFuncs, CheckSafetyRuleHeads, CheckSafetyRuleBodies, RewriteEquals,
        RewriteDynamicTerms, RewriteTestRulesForTracing, CheckRecursion, CheckTypes, CheckUnsafeBuiltins,
        CheckDeprecatedBuiltins, BuildRuleIndices, BuildComprehensionIndices, BuildRequiredCapabilities,
    ];

    /// <summary>
    /// The stages the default pipeline runs: <see cref="Upstream"/> with <see cref="RewriteNegationV2"/> directly after
    /// <see cref="ResolveRefs"/>, so every later stage (local vars, expression expansion, safety) sees v2 negations
    /// as <c>not</c> bodies, as the V2 parser produces them.
    /// </summary>
    public static IReadOnlyList<string> Default { get; } =
        [.. Upstream.Take(1), RewriteNegationV2, .. Upstream.Skip(1)];
}
