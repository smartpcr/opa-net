// -----------------------------------------------------------------------
// <copyright file="SyntaxToken.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>A token of a <see cref="SyntaxTree"/>: a <see cref="GreenToken"/> with an absolute position and a parent.</summary>
public sealed class SyntaxToken : SyntaxElement
{
    private IReadOnlyList<SyntaxTrivia>? leadingTrivia;
    private IReadOnlyList<SyntaxTrivia>? trailingTrivia;

    internal SyntaxToken(SyntaxTree tree, GreenToken green, SyntaxNode? parent, int position)
        : base(tree, green, parent, position)
    {
    }

    /// <summary>Gets the underlying green token.</summary>
    public new GreenToken Green => (GreenToken)base.Green;

    /// <summary>Gets the exact token text; empty when <see cref="IsMissing"/>.</summary>
    public string Text => this.Green.Text;

    /// <summary>Gets a value indicating whether error recovery inserted the token; it is absent from the source.</summary>
    public bool IsMissing => this.Green.IsMissing;

    /// <summary>Gets the trivia before the token, with absolute spans.</summary>
    public IReadOnlyList<SyntaxTrivia> LeadingTrivia => this.leadingTrivia ??= Place(this.Green.LeadingTrivia, this.Position);

    /// <summary>Gets the trivia after the token, with absolute spans.</summary>
    public IReadOnlyList<SyntaxTrivia> TrailingTrivia =>
        this.trailingTrivia ??= Place(this.Green.TrailingTrivia, this.Position + this.Green.LeadingWidth + this.Text.Length);

    /// <summary>Gets a value indicating whether a keyword kind.</summary>
    public bool IsKeyword => SyntaxFacts.IsKeyword(this.Kind);

    /// <inheritdoc/>
    public override string ToString() => this.Text;

    private static IReadOnlyList<SyntaxTrivia> Place(IReadOnlyList<GreenTrivia> trivia, int start)
    {
        var placed = new SyntaxTrivia[trivia.Count];
        for (var i = 0; i < placed.Length; i++)
        {
            placed[i] = new SyntaxTrivia(trivia[i].Kind, trivia[i].Text, new TextSpan(start, trivia[i].Text.Length));
            start += trivia[i].Text.Length;
        }

        return Array.AsReadOnly(placed);
    }
}
