// -----------------------------------------------------------------------
// <copyright file="RequiredCapabilitiesStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (buildRequiredCapabilities) and v1/ast/check.go
// (typeChecker.checkExpr's required-builtin recording) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>BuildRequiredCapabilities</c>: the builtins, features and future keywords the compiled modules need.
/// Upstream's type checker records the builtins of every call it checks; until <c>CheckTypes</c> and
/// <c>RewriteExprTerms</c> are ported, the builtins of every call (nested ones included, which RewriteExprTerms
/// would lift into expressions) in the final modules are collected here instead.
/// </summary>
internal static class RequiredCapabilitiesStage
{
    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.BuildRequiredCapabilities, context =>
    {
        var catalog = context.Capabilities.Catalog;
        var builtins = new SortedSet<string>(context.RequiredBuiltins, StringComparer.Ordinal);
        foreach (var module in context.SortedModules)
        {
            new AstVisitor(x =>
            {
                var op = x switch
                {
                    Expr { Terms: CallTerms ct } => ct.Terms[0].Value,
                    Term { Value: Call c } => c.Terms[0].Value,
                    _ => null,
                };
                if (op is Ref r && catalog.Contains(RegoText.Format(r)))
                {
                    builtins.Add(RegoText.Format(r));
                }

                if (x is Expr { FromAssignment: true })
                {
                    builtins.Add("assign");
                }

                return false;
            }).Walk(module);
        }

        var features = new SortedSet<string>(StringComparer.Ordinal);
        var keywords = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in context.SortedNames)
        {
            var baseline = context.Modules[name].RegoVersion;
            foreach (var imp in context.Imports.GetValueOrDefault(name) ?? [])
            {
                if (imp.Path.Value is not Ref path)
                {
                    continue;
                }

                var text = RegoText.Format(path);
                if (text == "rego.v2" && baseline < RegoVersion.V2)
                {
                    features.Add(CapabilityFeatures.RegoV2Import);
                }
                else if (path.Terms.Count >= 2 && path.Terms[0].Value is Var { Name: "future" } && path.Terms[1].Value is StringValue { Value: "keywords" })
                {
                    // parser.go futureKeywordsV1; v2 has none.
                    string[] importable = baseline == RegoVersion.V1 ? ["and", "not", "or"] : [];
                    if (path.Terms.Count == 2)
                    {
                        keywords.UnionWith(importable);
                    }
                    else if (path.Terms[2].Value is StringValue kw && importable.Contains(kw.Value))
                    {
                        keywords.Add(kw.Value);
                    }
                }
            }

            features.Add(baseline == RegoVersion.V2 ? CapabilityFeatures.RegoV2 : CapabilityFeatures.RegoV1);
        }

        if (builtins.Contains(TemplateStringBuiltin))
        {
            features.Add(CapabilityFeatures.TemplateStrings);
        }

        context.Required = new RequiredCapabilities([.. builtins], [.. features], [.. keywords]);
    });

    private const string TemplateStringBuiltin = "internal.template_string";
}
