// -----------------------------------------------------------------------
// <copyright file="LexerToken.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Text;

/// <summary>
/// A token produced by <see cref="Lexer"/> with its leading and trailing trivia. Trailing trivia is everything on
/// the token's line after it, up to and including the first line terminator; leading trivia is all other trivia
/// before it. Concatenating <see cref="ToFullString"/> of every token reproduces the source exactly.
/// </summary>
public sealed class LexerToken
{
    internal LexerToken(
        SyntaxKind kind,
        string text,
        TextSpan span,
        IReadOnlyList<SyntaxTrivia> leadingTrivia,
        IReadOnlyList<SyntaxTrivia> trailingTrivia,
        IReadOnlyList<Diagnostic> diagnostics,
        bool hasLeadingNewline)
    {
        this.Kind = kind;
        this.Text = text;
        this.Span = span;
        this.LeadingTrivia = leadingTrivia;
        this.TrailingTrivia = trailingTrivia;
        this.Diagnostics = diagnostics;
        this.HasLeadingNewline = hasLeadingNewline;
    }

    /// <summary>Gets the token kind.</summary>
    public SyntaxKind Kind { get; }

    /// <summary>Gets the exact source text of the token, without trivia.</summary>
    public string Text { get; }

    /// <summary>Gets the span of <see cref="Text"/>.</summary>
    public TextSpan Span { get; }

    /// <summary>Gets the trivia before the token.</summary>
    public IReadOnlyList<SyntaxTrivia> LeadingTrivia { get; }

    /// <summary>Gets the trivia after the token, up to and including the end of its line.</summary>
    public IReadOnlyList<SyntaxTrivia> TrailingTrivia { get; }

    /// <summary>Gets the lexical errors of the token and its trivia (<c>rego_parse_error</c>).</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Gets the span of the token including its trivia.</summary>
    public TextSpan FullSpan => TextSpan.FromBounds(
        this.LeadingTrivia.Count > 0 ? this.LeadingTrivia[0].Span.Start : this.Span.Start,
        this.TrailingTrivia.Count > 0 ? this.TrailingTrivia[^1].Span.End : this.Span.End);

    /// <summary>Gets a value indicating whether the token is a keyword.</summary>
    public bool IsKeyword => SyntaxFacts.IsKeyword(this.Kind);

    /// <summary>
    /// Gets a value indicating whether a line terminator separates this token from the previous one. Rego uses
    /// newlines as expression separators, so the parser needs this.
    /// </summary>
    public bool HasLeadingNewline { get; }

    /// <summary>Returns leading trivia, text and trailing trivia concatenated.</summary>
    public string ToFullString()
    {
        if (this.LeadingTrivia.Count == 0 && this.TrailingTrivia.Count == 0)
        {
            return this.Text;
        }

        var builder = new StringBuilder();
        foreach (var trivia in this.LeadingTrivia)
        {
            builder.Append(trivia.Text);
        }

        builder.Append(this.Text);
        foreach (var trivia in this.TrailingTrivia)
        {
            builder.Append(trivia.Text);
        }

        return builder.ToString();
    }

    /// <inheritdoc/>
    public override string ToString() => $"{this.Kind} '{this.Text}' {this.Span}";
}
