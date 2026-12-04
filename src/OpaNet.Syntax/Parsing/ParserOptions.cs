// -----------------------------------------------------------------------
// <copyright file="ParserOptions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Options of a parse (tech-spec 4.1).</summary>
/// <param name="Baseline">The baseline Rego version; a module's <c>import rego.v2</c> lifts V1 to V2 (C-5).</param>
/// <param name="ProcessAnnotations">Whether <c># METADATA</c> comment blocks are parsed into annotations.</param>
/// <param name="Features">Enabled OPA features; <see langword="null"/> means all OPA 1.23.0 features (C-7).</param>
public sealed record ParserOptions(
    RegoVersion Baseline = RegoVersion.V2,
    bool ProcessAnnotations = true,
    IReadOnlySet<string>? Features = null)
{
    /// <summary>The default maximum nesting depth (architecture.md 1.1.1).</summary>
    public const int DefaultMaxNestingDepth = 1000;

    /// <summary>Gets the default options: V2 baseline, annotations on, all features.</summary>
    public static ParserOptions Default { get; } = new();

    /// <summary>
    /// Gets the maximum nesting depth of terms and bodies; deeper input yields a parse error rather than unbounded
    /// recursion (architecture.md 1.1.1). Additive to the tech-spec record.
    /// </summary>
    public int MaxNestingDepth { get; init; } = DefaultMaxNestingDepth;
}
