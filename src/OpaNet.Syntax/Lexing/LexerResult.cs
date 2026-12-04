// -----------------------------------------------------------------------
// <copyright file="LexerResult.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Text;

/// <summary>The tokens of a whole text, as returned by <see cref="Lexer.Lex(SourceText, RegoVersion)"/>.</summary>
public sealed class LexerResult
{
    internal LexerResult(SourceText source, IReadOnlyList<LexerToken> tokens, IReadOnlyList<Diagnostic> diagnostics, KeywordSet keywords)
    {
        this.Source = source;
        this.Tokens = tokens;
        this.Diagnostics = diagnostics;
        this.Keywords = keywords;
    }

    /// <summary>Gets the lexed text.</summary>
    public SourceText Source { get; }

    /// <summary>Gets the tokens; the last is always <see cref="SyntaxKind.EndOfFileToken"/>.</summary>
    public IReadOnlyList<LexerToken> Tokens { get; }

    /// <summary>Gets the lexical diagnostics, in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Gets the keyword set in effect at the end of the text (after every keyword-changing import).</summary>
    public KeywordSet Keywords { get; }

    /// <summary>Concatenates every token with its trivia; always equal to <see cref="SourceText.Text"/>.</summary>
    public string ToFullString()
    {
        var builder = new StringBuilder(this.Source.Length);
        foreach (var token in this.Tokens)
        {
            foreach (var trivia in token.LeadingTrivia)
            {
                builder.Append(trivia.Text);
            }

            builder.Append(token.Text);
            foreach (var trivia in token.TrailingTrivia)
            {
                builder.Append(trivia.Text);
            }
        }

        return builder.ToString();
    }
}
