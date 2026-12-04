// -----------------------------------------------------------------------
// <copyright file="KeywordSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// The keywords in effect at a point of a module (architecture.md 2.1, C-3, C-5, C-7). Immutable.
/// <list type="bullet">
/// <item>Both baselines: <c>package import as default else not some with null true false if contains in every</c>
/// (OPA 1.x makes the v0 future keywords standard).</item>
/// <item><see cref="RegoVersion.V2"/> adds the reserved <c>and</c> and <c>or</c>.</item>
/// <item>At <see cref="RegoVersion.V1"/>, <c>import rego.v2</c> and <c>import future.keywords</c> add both;
/// <c>import future.keywords.and</c> / <c>.or</c> add one; <c>import future.keywords.not</c> adds no keyword but
/// switches on v2 <c>not</c> bodies. The keyword set equals the future keywords of OPA 1.23.0's default
/// capabilities (<c>and</c>, <c>not</c>, <c>or</c>).</item>
/// </list>
/// Upgrades take effect from the token that follows the import path, as upstream's <c>reclassifyKeyword</c> does.
/// Import validity (aliases, unknown keywords, imports at the v2 baseline) is reported by the parser, not here.
/// </summary>
public sealed class KeywordSet
{
    private static readonly KeywordSet V1Default = new(RegoVersion.V1, logicalAnd: false, logicalOr: false, notBodies: false, regoV2Import: false);
    private static readonly KeywordSet V2Default = new(RegoVersion.V2, logicalAnd: true, logicalOr: true, notBodies: true, regoV2Import: false);

    private KeywordSet(RegoVersion baseline, bool logicalAnd, bool logicalOr, bool notBodies, bool regoV2Import)
    {
        this.Baseline = baseline;
        this.LogicalAnd = logicalAnd;
        this.LogicalOr = logicalOr;
        this.NotBodies = notBodies;
        this.HasRegoV2Import = regoV2Import;
    }

    /// <summary>Gets the baseline the module is lexed at.</summary>
    public RegoVersion Baseline { get; }

    /// <summary>Gets a value indicating whether <c>and</c> is a keyword.</summary>
    public bool LogicalAnd { get; }

    /// <summary>Gets a value indicating whether <c>or</c> is a keyword.</summary>
    public bool LogicalOr { get; }

    /// <summary>Gets a value indicating whether v2 <c>not</c> semantics (implicit bodies) apply (C-6).</summary>
    public bool NotBodies { get; }

    /// <summary>Gets a value indicating whether a V1 module imported <c>rego.v2</c>, upgrading it to v2 (C-3).</summary>
    public bool HasRegoV2Import { get; }

    /// <summary>Returns the keyword set a module starts with at <paramref name="baseline"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="baseline"/> is not V1 or V2 (C-2).</exception>
    public static KeywordSet ForBaseline(RegoVersion baseline) => baseline switch
    {
        RegoVersion.V1 => V1Default,
        RegoVersion.V2 => V2Default,
        _ => throw new ArgumentOutOfRangeException(nameof(baseline), baseline, "Only Rego V1 and V2 are supported (opanet_invalid_rego_version)."),
    };

    /// <summary>
    /// Classifies a word: returns its keyword kind when it is a keyword in this set, otherwise
    /// <see cref="SyntaxKind.IdentifierToken"/>.
    /// </summary>
    public SyntaxKind Classify(ReadOnlySpan<char> word)
    {
        var kind = SyntaxFacts.GetKeywordKind(word);
        return kind switch
        {
            SyntaxKind.None => SyntaxKind.IdentifierToken,
            SyntaxKind.AndKeyword when !this.LogicalAnd => SyntaxKind.IdentifierToken,
            SyntaxKind.OrKeyword when !this.LogicalOr => SyntaxKind.IdentifierToken,
            _ => kind,
        };
    }

    /// <summary>Returns whether <paramref name="word"/> is a keyword in this set.</summary>
    public bool IsKeyword(ReadOnlySpan<char> word) => this.Classify(word) != SyntaxKind.IdentifierToken;

    /// <summary>
    /// Returns the set in effect after an unaliased <c>import</c> of <paramref name="path"/> (its segments, e.g.
    /// <c>["future", "keywords", "and"]</c>). Imports that do not change keywords return this instance.
    /// </summary>
    public KeywordSet WithImport(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (this.Baseline != RegoVersion.V1 || path.Count < 2)
        {
            return this;
        }

        return (path[0], path[1], path.Count) switch
        {
            ("rego", "v2", 2) => this.With(logicalAnd: true, logicalOr: true, notBodies: true, regoV2Import: true),
            ("future", "keywords", 2) => this.With(logicalAnd: true, logicalOr: true, notBodies: true),
            ("future", "keywords", 3) => path[2] switch
            {
                "and" => this.With(logicalAnd: true),
                "or" => this.With(logicalOr: true),
                "not" => this.With(notBodies: true),
                _ => this,
            },
            _ => this,
        };
    }

    private KeywordSet With(bool logicalAnd = false, bool logicalOr = false, bool notBodies = false, bool regoV2Import = false)
    {
        var next = new KeywordSet(
            this.Baseline,
            this.LogicalAnd || logicalAnd,
            this.LogicalOr || logicalOr,
            this.NotBodies || notBodies,
            this.HasRegoV2Import || regoV2Import);
        return next.LogicalAnd == this.LogicalAnd && next.LogicalOr == this.LogicalOr &&
               next.NotBodies == this.NotBodies && next.HasRegoV2Import == this.HasRegoV2Import
            ? this
            : next;
    }
}
