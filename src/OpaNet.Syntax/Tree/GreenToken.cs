// -----------------------------------------------------------------------
// <copyright file="GreenToken.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Text;

/// <summary>
/// A position-free token: kind, exact text and the trivia around it (architecture.md 3.1). A <em>missing</em>
/// token is inserted by error recovery where the grammar requires a token the source lacks; it has no text and no
/// trivia, so the tree still prints back to the source byte for byte.
/// </summary>
public sealed class GreenToken : GreenNode
{
    private static readonly GreenTrivia[] NoTrivia = [];

    /// <summary>Initializes a new instance of the <see cref="GreenToken"/> class.</summary>
    /// <param name="kind">A token kind (<see cref="SyntaxFacts.IsToken"/>).</param>
    /// <param name="text">The exact token text.</param>
    /// <param name="leadingTrivia">Trivia before the token.</param>
    /// <param name="trailingTrivia">Trivia after the token.</param>
    /// <param name="diagnostics">Errors of the token and its trivia, offsets relative to the token's full start.</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is not a token kind.</exception>
    public GreenToken(
        SyntaxKind kind,
        string text,
        IEnumerable<GreenTrivia>? leadingTrivia = null,
        IEnumerable<GreenTrivia>? trailingTrivia = null,
        IEnumerable<GreenDiagnostic>? diagnostics = null)
        : this(kind, text, ToArray(leadingTrivia), ToArray(trailingTrivia), diagnostics, isMissing: false)
    {
    }

    private GreenToken(
        SyntaxKind kind,
        string text,
        GreenTrivia[] leading,
        GreenTrivia[] trailing,
        IEnumerable<GreenDiagnostic>? diagnostics,
        bool isMissing)
        : base(RequireTokenKind(kind), [], diagnostics, (text ?? throw new ArgumentNullException(nameof(text))).Length + Sum(leading) + Sum(trailing))
    {
        this.Text = text;
        this.LeadingTrivia = Array.AsReadOnly(leading);
        this.TrailingTrivia = Array.AsReadOnly(trailing);
        this.LeadingWidth = Sum(leading);
        this.TrailingWidth = Sum(trailing);
        this.IsMissing = isMissing;
        if (isMissing)
        {
            this.ContainsErrors = true;
        }
    }

    /// <summary>Gets the exact text of the token without trivia; empty for a missing token.</summary>
    public string Text { get; }

    /// <summary>Gets the trivia before the token.</summary>
    public IReadOnlyList<GreenTrivia> LeadingTrivia { get; }

    /// <summary>Gets the trivia after the token, up to and including the end of its line.</summary>
    public IReadOnlyList<GreenTrivia> TrailingTrivia { get; }

    /// <summary>Gets the total width of <see cref="LeadingTrivia"/>.</summary>
    public int LeadingWidth { get; }

    /// <summary>Gets the total width of <see cref="TrailingTrivia"/>.</summary>
    public int TrailingWidth { get; }

    /// <summary>Gets a value indicating whether the token was inserted by error recovery and is absent from the source.</summary>
    public bool IsMissing { get; }

    /// <inheritdoc/>
    public override bool IsToken => true;

    /// <summary>Gets a value indicating whether a line terminator is part of the leading trivia.</summary>
    public bool HasNewlineInLeadingTrivia => this.LeadingTrivia.Any(t => t.Kind == SyntaxKind.NewlineTrivia);

    /// <summary>Creates a missing token of <paramref name="kind"/>, optionally carrying the error that explains it.</summary>
    public static GreenToken Missing(SyntaxKind kind, IEnumerable<GreenDiagnostic>? diagnostics = null) =>
        new(kind, string.Empty, NoTrivia, NoTrivia, diagnostics, isMissing: true);

    /// <summary>
    /// Converts a lexer token to a green token. Its lexical diagnostics, which carry absolute spans, are rebased to
    /// the token's full start so the green token stays position-free.
    /// </summary>
    public static GreenToken FromLexer(LexerToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var fullStart = token.FullSpan.Start;
        var diagnostics = token.Diagnostics.Count == 0
            ? null
            : token.Diagnostics.Select(d => GreenDiagnostic.FromAbsolute(d, fullStart));
        return new GreenToken(
            token.Kind,
            token.Text,
            token.LeadingTrivia.Select(t => new GreenTrivia(t.Kind, t.Text)),
            token.TrailingTrivia.Select(t => new GreenTrivia(t.Kind, t.Text)),
            diagnostics);
    }

    /// <inheritdoc/>
    public override string ToString() => this.IsMissing ? $"{this.Kind} <missing>" : $"{this.Kind} '{this.Text}'";

    internal void WriteTokenTo(StringBuilder builder)
    {
        foreach (var trivia in this.LeadingTrivia)
        {
            builder.Append(trivia.Text);
        }

        builder.Append(this.Text);
        foreach (var trivia in this.TrailingTrivia)
        {
            builder.Append(trivia.Text);
        }
    }

    private static SyntaxKind RequireTokenKind(SyntaxKind kind) =>
        SyntaxFacts.IsToken(kind) ? kind : throw new ArgumentException($"{kind} is not a token kind.", nameof(kind));

    private static GreenTrivia[] ToArray(IEnumerable<GreenTrivia>? trivia) => trivia is null ? NoTrivia : [.. trivia];

    private static int Sum(GreenTrivia[] trivia)
    {
        var width = 0;
        foreach (var t in trivia)
        {
            width += t.Text.Length;
        }

        return width;
    }
}
