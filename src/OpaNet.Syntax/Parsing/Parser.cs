// -----------------------------------------------------------------------
// <copyright file="Parser.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// The hand-written, error-recovering Rego parser (architecture.md 3.1). It lexes the module, builds a green tree in
/// which every token and trivia is kept, and inserts missing tokens and <see cref="SyntaxKind.ErrorNode"/>s instead
/// of stopping at the first error, so every input yields a tree. Error texts are upstream OPA 1.23.0's (C-9).
/// </summary>
public sealed class Parser : IRegoParser
{
    /// <summary>Gets the shared, stateless instance.</summary>
    public static Parser Instance { get; } = new();

    /// <summary>Parses <paramref name="text"/> with <paramref name="options"/> (default options when null).</summary>
    /// <param name="text">The module source.</param>
    /// <param name="options">The parse options.</param>
    /// <returns>The lossless tree.</returns>
    public static SyntaxTree ParseText(string text, ParserOptions? options = null) =>
        Instance.Parse(SourceText.From(text ?? throw new ArgumentNullException(nameof(text))), options ?? ParserOptions.Default);

    /// <inheritdoc/>
    public SyntaxTree Parse(SourceText text, ParserOptions options) => ParseCore(text, options ?? ParserOptions.Default, old: null);

    /// <summary>
    /// Parses <paramref name="text"/>, an edited version of <paramref name="oldTree"/>'s source, with the old tree's
    /// options. Unchanged, error-free top-level statements keep their <see cref="GreenNode"/> instances; the result
    /// equals <see cref="Parse(SourceText, ParserOptions)"/> of <paramref name="text"/>.
    /// </summary>
    /// <param name="oldTree">The tree of the text before the edit.</param>
    /// <param name="text">The edited text.</param>
    /// <returns>The tree of <paramref name="text"/>.</returns>
    public SyntaxTree Reparse(SyntaxTree oldTree, SourceText text)
    {
        ArgumentNullException.ThrowIfNull(oldTree);
        return ParseCore(text, oldTree.Options, oldTree);
    }

    private static SyntaxTree ParseCore(SourceText text, ParserOptions options, SyntaxTree? old)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lexed = Lexer.Lex(text, options.Baseline);
        var reuse = old is null ? null : IncrementalReuse.Create(old, text, lexed);

        // Imports precede rules, so the final keyword set is the one every rule is parsed under.
        var root = new ParserSession(lexed.Tokens, lexed.Keywords, options.MaxNestingDepth, reuse).ParseModule();

        // C-5: a module is V2 when parsed at the V2 baseline or when it imports rego.v2.
        var effective = lexed.Keywords.Baseline == RegoVersion.V2 || lexed.Keywords.HasRegoV2Import
            ? RegoVersion.V2
            : RegoVersion.V1;
        return new SyntaxTree(text, root, effective, options) { Tokens = lexed.Tokens, Keywords = lexed.Keywords };
    }
}
