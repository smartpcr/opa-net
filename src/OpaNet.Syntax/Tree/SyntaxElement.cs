// -----------------------------------------------------------------------
// <copyright file="SyntaxElement.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// Base of the red layer: a <see cref="GreenNode"/> placed in a <see cref="SyntaxTree"/> at an absolute position
/// with a parent (architecture.md 3.1). Red elements are created lazily as the tree is walked.
/// </summary>
public abstract class SyntaxElement
{
    private protected SyntaxElement(SyntaxTree tree, GreenNode green, SyntaxNode? parent, int position)
    {
        this.Tree = tree;
        this.Green = green;
        this.Parent = parent;
        this.Position = position;
    }

    /// <summary>Gets the tree this element belongs to.</summary>
    public SyntaxTree Tree { get; }

    /// <summary>Gets the underlying position-free node.</summary>
    public GreenNode Green { get; }

    /// <summary>Gets the parent node; <see langword="null"/> for the root.</summary>
    public SyntaxNode? Parent { get; }

    /// <summary>Gets the absolute start of <see cref="FullSpan"/>, in UTF-16 offsets.</summary>
    public int Position { get; }

    /// <summary>Gets the kind.</summary>
    public SyntaxKind Kind => this.Green.Kind;

    /// <summary>Gets the span including all trivia.</summary>
    public TextSpan FullSpan => new(this.Position, this.Green.FullWidth);

    /// <summary>Gets the span without the leading trivia of the first token and the trailing trivia of the last.</summary>
    public TextSpan Span => new(this.Position + this.Green.LeadingTriviaWidth, this.Green.Width);

    /// <summary>Gets a value indicating whether the subtree holds an error node, a missing token or a diagnostic.</summary>
    public bool ContainsErrors => this.Green.ContainsErrors;

    /// <summary>Gets the OPA location (row, code-point column, text) of <see cref="Span"/>.</summary>
    public Location Location => this.Tree.Source.GetLocation(this.Span);

    /// <summary>Returns the exact source text including trivia.</summary>
    public string ToFullString() => this.Green.ToFullString();

    /// <summary>Returns the source text of <see cref="Span"/>.</summary>
    public override string ToString() => this.Tree.Source.ToString(this.Span);
}
