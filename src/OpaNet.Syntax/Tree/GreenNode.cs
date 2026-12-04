// -----------------------------------------------------------------------
// <copyright file="GreenNode.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Text;

/// <summary>
/// An immutable, position-free node of the lossless syntax tree (architecture.md 2.1, 3.1). A green node knows its
/// kind, its children and its full width (text plus trivia) but not where it sits, so one instance can be shared by
/// several trees: incremental reparse re-uses the green nodes of unchanged rules. Positions, parents and absolute
/// diagnostics are added lazily by the red layer (<see cref="SyntaxNode"/>, <see cref="SyntaxToken"/>).
/// </summary>
public class GreenNode
{
    // Wrapped so callers cannot cast the lists back to arrays and mutate a shared, width-cached node.
    private static readonly IReadOnlyList<GreenNode> NoChildren = Array.AsReadOnly(Array.Empty<GreenNode>());
    private static readonly IReadOnlyList<GreenDiagnostic> NoDiagnostics = Array.AsReadOnly(Array.Empty<GreenDiagnostic>());

    /// <summary>Initializes a new instance of the <see cref="GreenNode"/> class.</summary>
    /// <param name="kind">A node kind (<see cref="SyntaxFacts.IsNode"/>).</param>
    /// <param name="children">The children in source order; tokens and nodes.</param>
    /// <param name="diagnostics">Errors of this node, with offsets relative to its full start.</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is not a node kind.</exception>
    public GreenNode(SyntaxKind kind, IEnumerable<GreenNode> children, IEnumerable<GreenDiagnostic>? diagnostics = null)
        : this(RequireNodeKind(kind), children is null ? throw new ArgumentNullException(nameof(children)) : [.. children], diagnostics)
    {
    }

    private protected GreenNode(SyntaxKind kind, GreenNode[] children, IEnumerable<GreenDiagnostic>? diagnostics, int ownWidth = 0)
    {
        this.Kind = kind;
        this.Children = children.Length == 0 ? NoChildren : Array.AsReadOnly(children);
        this.Diagnostics = diagnostics is null ? NoDiagnostics : Array.AsReadOnly<GreenDiagnostic>([.. diagnostics]);
        var width = ownWidth;
        var containsErrors = kind == SyntaxKind.ErrorNode || this.Diagnostics.Count > 0;
        foreach (var child in children)
        {
            ArgumentNullException.ThrowIfNull(child, nameof(children));
            width += child.FullWidth;
            containsErrors |= child.ContainsErrors;
        }

        this.FullWidth = width;
        this.ContainsErrors = containsErrors;
    }

    /// <summary>Gets the kind.</summary>
    public SyntaxKind Kind { get; }

    /// <summary>Gets the width of the node's text including all trivia, in UTF-16 units.</summary>
    public int FullWidth { get; }

    /// <summary>Gets the children in source order (empty for tokens).</summary>
    public IReadOnlyList<GreenNode> Children { get; }

    /// <summary>Gets the errors attached to this node itself (not to its descendants).</summary>
    public IReadOnlyList<GreenDiagnostic> Diagnostics { get; }

    /// <summary>Gets a value indicating whether this is a <see cref="GreenToken"/>.</summary>
    public virtual bool IsToken => false;

    /// <summary>
    /// Gets a value indicating whether this subtree holds an <see cref="SyntaxKind.ErrorNode"/>, a missing token or
    /// a diagnostic. Lowering drops rules for which this is true (stage 2.3).
    /// </summary>
    public bool ContainsErrors { get; private protected init; }

    /// <summary>Gets the width of the leading trivia of the first token that has text or trivia.</summary>
    public int LeadingTriviaWidth => this.FirstToken() is { } token ? token.LeadingWidth : 0;

    /// <summary>Gets the width of the trailing trivia of the last token that has text or trivia.</summary>
    public int TrailingTriviaWidth => this.LastToken() is { } token ? token.TrailingWidth : 0;

    /// <summary>Gets the width without the leading trivia of the first token and the trailing trivia of the last.</summary>
    public int Width => Math.Max(0, this.FullWidth - this.LeadingTriviaWidth - this.TrailingTriviaWidth);

    /// <summary>Returns the first descendant token (or this token) with a non-zero full width.</summary>
    public GreenToken? FirstToken() => this.EdgeToken(first: true);

    /// <summary>Returns the last descendant token (or this token) with a non-zero full width.</summary>
    public GreenToken? LastToken() => this.EdgeToken(first: false);

    /// <summary>Returns every descendant token in source order, missing tokens included. Iterative, so deep trees are safe.</summary>
    public IEnumerable<GreenToken> DescendantTokens()
    {
        var stack = new Stack<(GreenNode Node, int Next)>();
        stack.Push((this, 0));
        while (stack.Count > 0)
        {
            var (node, next) = stack.Pop();
            if (node is GreenToken token)
            {
                yield return token;
                continue;
            }

            if (next < node.Children.Count)
            {
                stack.Push((node, next + 1));
                stack.Push((node.Children[next], 0));
            }
        }
    }

    /// <summary>Appends the exact source text of this subtree, trivia included, to <paramref name="builder"/>.</summary>
    public void WriteTo(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var token in this.DescendantTokens())
        {
            token.WriteTokenTo(builder);
        }
    }

    /// <summary>Returns the exact source text of this subtree, trivia included.</summary>
    public string ToFullString()
    {
        var builder = new StringBuilder(this.FullWidth);
        this.WriteTo(builder);
        return builder.ToString();
    }

    /// <inheritdoc/>
    public override string ToString() => $"{this.Kind} (width {this.FullWidth})";

    private static SyntaxKind RequireNodeKind(SyntaxKind kind) =>
        SyntaxFacts.IsNode(kind) ? kind : throw new ArgumentException($"{kind} is not a node kind.", nameof(kind));

    private GreenToken? EdgeToken(bool first)
    {
        var node = this;
        while (node is not GreenToken)
        {
            GreenNode? next = null;
            var count = node.Children.Count;
            for (var i = 0; i < count; i++)
            {
                var child = node.Children[first ? i : count - 1 - i];
                if (child.FullWidth > 0)
                {
                    next = child;
                    break;
                }
            }

            if (next is null)
            {
                return null;
            }

            node = next;
        }

        return node.FullWidth > 0 ? (GreenToken)node : null;
    }
}
