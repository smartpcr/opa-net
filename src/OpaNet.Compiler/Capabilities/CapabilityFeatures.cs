// -----------------------------------------------------------------------
// <copyright file="CapabilityFeatures.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Feature names from open-policy-agent/opa v1/ast/capabilities.go at commit 7c0ba9d (tag v1.23.0).
namespace OpaNet.Rego.Compiler;

/// <summary>The capability feature names of OPA 1.23.0 (architecture.md 2.3.1, Appendix A E5).</summary>
public static class CapabilityFeatures
{
    /// <summary>Keywords may appear in reference terms (<c>a.in.b</c>).</summary>
    public const string KeywordsInRefs = "keywords_in_refs";

    /// <summary>The Rego v1 baseline.</summary>
    public const string RegoV1 = "rego_v1";

    /// <summary>The Rego v2 baseline (implies <see cref="KeywordsInRefs"/> and <see cref="TemplateStrings"/>, C-7).</summary>
    public const string RegoV2 = "rego_v2";

    /// <summary>The <c>import rego.v2</c> statement.</summary>
    public const string RegoV2Import = "rego_v2_import";

    /// <summary>Template strings (<c>$"..."</c>).</summary>
    public const string TemplateStrings = "template_strings";

    /// <summary>All five OPA 1.23.0 features, sorted.</summary>
    public static readonly IReadOnlyList<string> All = [KeywordsInRefs, RegoV1, RegoV2, RegoV2Import, TemplateStrings];
}
