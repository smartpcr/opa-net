// -----------------------------------------------------------------------
// <copyright file="SyntaxTree.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// The lossless syntax tree of one module (architecture.md 3.1): the source, the green root, the effective Rego
/// version (C-5) and every diagnostic in source order. Printing the root's tokens and trivia reproduces
/// <see cref="Source"/> byte for byte.
/// </summary>
public sealed class SyntaxTree
{
    private SyntaxNode? root;
    private IReadOnlyList<Diagnostic>? diagnostics;

    /// <summary>Initializes a new instance of the <see cref="SyntaxTree"/> class.</summary>
    /// <param name="source">The parsed text.</param>
    /// <param name="greenRoot">The green root; its full width must equal the length of <paramref name="source"/>.</param>
    /// <param name="effectiveVersion">The module's effective Rego version.</param>
    /// <param name="options">The options used to parse.</param>
    /// <exception cref="ArgumentException">The root does not cover the source exactly.</exception>
    public SyntaxTree(SourceText source, GreenNode greenRoot, RegoVersion effectiveVersion, ParserOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(greenRoot);
        if (greenRoot.IsToken)
        {
            throw new ArgumentException("The root must be a node.", nameof(greenRoot));
        }

        if (greenRoot.FullWidth != source.Length)
        {
            throw new ArgumentException(
                $"The root covers {greenRoot.FullWidth} characters but the source has {source.Length}.",
                nameof(greenRoot));
        }

        this.Source = source;
        this.GreenRoot = greenRoot;
        this.EffectiveVersion = effectiveVersion;
        this.Options = options ?? ParserOptions.Default;
    }

    /// <summary>Gets the parsed text.</summary>
    public SourceText Source { get; }

    /// <summary>Gets the position-free root.</summary>
    public GreenNode GreenRoot { get; }

    /// <summary>Gets the red root, created on first access.</summary>
    public SyntaxNode Root
    {
        get
        {
            var current = Volatile.Read(ref this.root);
            if (current is not null)
            {
                return current;
            }

            var created = new SyntaxNode(this, this.GreenRoot, parent: null, position: 0);
            return Interlocked.CompareExchange(ref this.root, created, null) ?? created;
        }
    }

    /// <summary>Gets the effective Rego version: V2 when the baseline is V2 or the module imports <c>rego.v2</c>.</summary>
    public RegoVersion EffectiveVersion { get; }

    /// <summary>Gets the options used to parse.</summary>
    public ParserOptions Options { get; }

    /// <summary>Gets every diagnostic of the tree with absolute locations, in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => this.diagnostics ??= this.CollectDiagnostics();

    /// <summary>Gets a value indicating whether the tree has any error.</summary>
    public bool ContainsErrors => this.GreenRoot.ContainsErrors;

    /// <summary>Gets the lexer tokens the tree was parsed from, kept for incremental reparsing.</summary>
    internal IReadOnlyList<LexerToken>? Tokens { get; init; }

    /// <summary>Gets the keywords the rules were parsed under, kept for incremental reparsing.</summary>
    internal KeywordSet? Keywords { get; init; }

    /// <summary>
    /// Applies <paramref name="changes"/> to <see cref="Source"/> and reparses with the same options, reusing the green
    /// nodes of unchanged, error-free top-level statements. The result equals a full parse of the new text.
    /// </summary>
    /// <param name="changes">Non-overlapping edits relative to <see cref="Source"/>.</param>
    /// <returns>The tree of the edited text.</returns>
    public SyntaxTree WithChanges(params TextChange[] changes) => Parser.Instance.Reparse(this, this.Source.WithChanges(changes));

    /// <summary>Returns the source text reconstructed from the tree's tokens and trivia.</summary>
    public string ToFullString() => this.GreenRoot.ToFullString();

    private IReadOnlyList<Diagnostic> CollectDiagnostics()
    {
        var found = new List<Diagnostic>();
        var stack = new Stack<(GreenNode Node, int Position)>();
        stack.Push((this.GreenRoot, 0));
        while (stack.Count > 0)
        {
            var (node, position) = stack.Pop();
            if (!node.ContainsErrors)
            {
                continue;
            }

            foreach (var diagnostic in node.Diagnostics)
            {
                var start = Math.Clamp(position + diagnostic.Offset, 0, this.Source.Length);
                var span = new TextSpan(start, Math.Clamp(diagnostic.Length, 0, this.Source.Length - start));
                found.Add(Diagnostic.Error(diagnostic.Code, diagnostic.Message, this.Source.GetLocation(span), span) with
                {
                    OmitsParserDetail = diagnostic.OmitsParserDetail,
                });
            }

            var childPositions = new int[node.Children.Count];
            var childPosition = position;
            for (var i = 0; i < childPositions.Length; i++)
            {
                childPositions[i] = childPosition;
                childPosition += node.Children[i].FullWidth;
            }

            for (var i = childPositions.Length - 1; i >= 0; i--)
            {
                stack.Push((node.Children[i], childPositions[i]));
            }
        }

        // Stable: a parent's diagnostics precede its children's at the same offset.
        return Array.AsReadOnly(found.Select((d, i) => (d, i)).OrderBy(p => p.d.Span!.Value.Start).ThenBy(p => p.i).Select(p => p.d).ToArray());
    }
}
